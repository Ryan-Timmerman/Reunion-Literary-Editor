using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>A universe's structure as an administrator edits it: the structure and the version it was read at (A.12).</summary>
public sealed record StructureEditState(UniverseStructure Structure, int Version, IReadOnlyList<string>? ArchivedKeys = null)
{
    /// <summary>
    /// The keys of views, types and reference types this universe has archived. A new part must not take one: a key is how an edit
    /// matches parts, so a new "event" would silently bring the archived Event type, and its nodes, back.
    /// </summary>
    public IReadOnlyList<string> ArchivedKeys { get; } = ArchivedKeys ?? [];
}

/// <summary>A view, node type or reference type that an edit archives, and how much of the universe it touches.</summary>
public sealed record ArchivedItem(string Key, string Name, int Count);

/// <summary>
/// What a structure edit would archive, so the editor can ask for confirmation before it does (A.12, "Decided in Phase 8
/// planning"). Counts are live nodes for views and node types and live references for reference types.
/// </summary>
public sealed record StructurePlan(
    IReadOnlyList<ArchivedItem> Views,
    IReadOnlyList<ArchivedItem> NodeTypes,
    IReadOnlyList<ArchivedItem> ReferenceTypes,
    IReadOnlyList<ArchivedItem>? Unreached = null)
{
    /// <summary>
    /// Types that stay, but that no view would show any more, with how many of their nodes sit directly under the universe and so can
    /// only be reached through a view. Nothing is archived for them, but those nodes would be in no list at all.
    /// </summary>
    public IReadOnlyList<ArchivedItem> Unreached { get; } = Unreached ?? [];

    public bool ArchivesAnything => Views.Count + NodeTypes.Count + ReferenceTypes.Count + Unreached.Count > 0;

    public bool TouchesContent => Views.Any(v => v.Count > 0) || NodeTypes.Any(t => t.Count > 0) || ReferenceTypes.Any(t => t.Count > 0) || Unreached.Any(t => t.Count > 0);
}

/// <summary>
/// Administrators' edits to a universe's structure (F-111, A.12). Nothing is deleted: what an edit removes is archived (Q-02),
/// and the universe's palette and settings are left alone (they have their own editors, F-72). Every method needs a server
/// administrator, who needs no access to the universe: the structure isn't content (F-111.1).
/// </summary>
public sealed class StructureService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>The universe's live structure, with the version a later <see cref="ApplyAsync"/> must name.</summary>
    public async Task<StructureEditState> GetAsync(Guid universeId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var universe = await db.Universes.AsNoTracking().SingleOrDefaultAsync(u => u.Id == universeId, ct).ConfigureAwait(false)
            ?? throw NotFound("universe", universeId);
        var archived = (await db.UniverseViews.AsNoTracking().Where(x => x.UniverseId == universeId && x.IsArchived).Select(x => x.Key).ToListAsync(ct).ConfigureAwait(false))
            .Concat(await db.NodeTypes.AsNoTracking().Where(x => x.UniverseId == universeId && x.IsArchived).Select(x => x.Key).ToListAsync(ct).ConfigureAwait(false))
            .Concat(await db.ReferenceTypes.AsNoTracking().Where(x => x.UniverseId == universeId && x.IsArchived).Select(x => x.Key).ToListAsync(ct).ConfigureAwait(false))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return new StructureEditState(await ReadStructureAsync(db, universeId, ct).ConfigureAwait(false), universe.StructureVersion, archived);
    }

    /// <summary>What <see cref="ApplyAsync"/> would archive, without changing anything.</summary>
    public async Task<StructurePlan> PlanAsync(Guid universeId, UniverseStructure desired, CancellationToken ct = default)
    {
        RequireAdmin();
        UniverseService.EnsureValid(desired);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (!await db.Universes.AnyAsync(u => u.Id == universeId, ct).ConfigureAwait(false))
        {
            throw NotFound("universe", universeId);
        }

        var rows = await StructureRows.LoadAsync(db, universeId, ct).ConfigureAwait(false);
        return await PlanAsync(db, universeId, rows, desired, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes the universe's structure match <paramref name="desired"/>, matching views, types, rules and reference types by key.
    /// What is missing from it is archived; what is archived and present again is un-archived. Fails with
    /// <see cref="DataErrorCode.Conflict"/> if the structure changed since <paramref name="expectedVersion"/>.
    /// </summary>
    /// <returns>The new structure version, and what was archived.</returns>
    public async Task<(int Version, StructurePlan Archived)> ApplyAsync(
        Guid universeId, UniverseStructure desired, int expectedVersion, CancellationToken ct = default)
    {
        RequireAdmin();
        UniverseService.EnsureValid(desired);

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        var universe = await db.Universes.SingleOrDefaultAsync(u => u.Id == universeId, ct).ConfigureAwait(false)
            ?? throw NotFound("universe", universeId);
        if (universe.StructureVersion != expectedVersion)
        {
            throw new DataException(DataErrorCode.Conflict, "Someone else changed this universe's structure. Reload it and make your changes again.");
        }

        var views = await db.UniverseViews.Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var types = await db.NodeTypes.Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var childRules = await db.NodeTypeChildRules.Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var referenceTypes = await db.ReferenceTypes.Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var referenceRules = await db.ReferenceTypeRules.Where(x => x.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var rows = new StructureRows.Rows(views, types, childRules, referenceTypes, referenceRules);

        var plan = await PlanAsync(db, universeId, rows, desired, ct).ConfigureAwait(false);
        await CheckRefusalsAsync(db, universeId, rows, desired, ct).ConfigureAwait(false);

        // Reference types first, then views, then node types: each refers to the one before (A.12 keys → IDs).
        var referenceIds = Sync(referenceTypes, desired.ReferenceTypes, r => r.Key, d => d.Key,
            create: d => new ReferenceType { Id = NewId(), UniverseId = universeId, Key = d.Key, Name = d.Name, ForwardLabel = d.ForwardLabel, ReverseLabel = d.ReverseLabel, IsDirectional = d.IsDirectional, IsTimed = d.IsTimed },
            update: (r, d) =>
            {
                r.SystemKey = d.SystemKey;
                r.Name = d.Name;
                r.ForwardLabel = d.ForwardLabel;
                r.ReverseLabel = d.ReverseLabel;
                r.IsDirectional = d.IsDirectional;
                r.IsTimed = d.IsTimed;
                r.ColorHex = d.ColorHex;
                r.Icon = d.Icon;
            },
            archive: (r, archived) => r.IsArchived = archived,
            add: db.ReferenceTypes.Add);
        var referenceTypeIds = referenceIds.ToDictionary(p => p.Key, p => p.Value.Id);

        var viewIds = Sync(views, desired.Views, v => v.Key, d => d.Key,
            create: d => new UniverseView { Id = NewId(), UniverseId = universeId, Key = d.Key, Name = d.Name },
            update: (v, d) =>
            {
                v.Name = d.Name;
                v.Icon = d.Icon;
                v.SortOrder = d.SortOrder;
                v.Kind = d.Kind;
                v.FilterReferenceTypeId = d.FilterReferenceTypeKey is { } k ? referenceTypeIds[k] : null;
            },
            archive: (v, archived) => v.IsArchived = archived,
            add: db.UniverseViews.Add);
        var viewKeyIds = viewIds.ToDictionary(p => p.Key, p => p.Value.Id);

        var typeIds = Sync(types, desired.NodeTypes, t => t.Key, d => d.Key,
            create: d => new NodeType
            {
                Id = NewId(), UniverseId = universeId, Key = d.Key, SystemKey = d.SystemKey, IsSystem = d.IsSystem,
                Name = d.Name, PluralName = d.PluralName, DefaultNewName = d.DefaultNewName, ColorHex = d.ColorHex ?? "", HasDocument = d.HasDocument, DateMode = d.DateMode,
            },
            update: (t, d) =>
            {
                t.Name = d.Name;
                t.PluralName = d.PluralName;
                t.DefaultNewName = d.DefaultNewName;
                t.HasDocument = d.HasDocument;
                t.DateMode = d.DateMode;
                t.ViewId = d.ViewKey is { } k ? viewKeyIds[k] : null;
                t.SortOrder = d.SortOrder;
                t.ColorHex = d.ColorHex ?? "";
                t.Icon = d.Icon;
                t.DefaultTagShape = (int)d.DefaultTag.Shape;
                t.DefaultTagFill = d.DefaultTag.Fill;
                t.DefaultTagStroke = d.DefaultTag.Stroke;
                t.DefaultTagBackground = d.DefaultTag.Background;
                t.ManuscriptRole = d.ManuscriptRole;
            },
            archive: (t, archived) => t.IsArchived = archived,
            add: db.NodeTypes.Add);
        var typeKeyIds = typeIds.ToDictionary(p => p.Key, p => p.Value.Id);

        SyncChildRules(db, universeId, childRules, desired.ChildRules, typeKeyIds);
        SyncReferenceRules(db, universeId, referenceRules, desired.ReferenceRules, referenceTypeIds, typeKeyIds);

        universe.StructureVersion++;
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return (universe.StructureVersion, plan);
    }

    private void RequireAdmin()
    {
        if (!Deps.User.IsServerAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can view or edit a universe's structure.");
        }
    }

    /// <summary>The live structure with the universe's current palette and settings (never content).</summary>
    internal static async Task<UniverseStructure> ReadStructureAsync(ReunionDbContext db, Guid universeId, CancellationToken ct)
    {
        var rows = await StructureRows.LoadAsync(db, universeId, ct).ConfigureAwait(false);
        var palette = await db.TagPalette.AsNoTracking().Current().Where(p => p.UniverseId == universeId)
            .OrderBy(p => p.Slot).Select(p => p.ColorHex).ToListAsync(ct).ConfigureAwait(false);
        var settings = await db.UniverseSettings.AsNoTracking().Current().Where(s => s.UniverseId == universeId)
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct).ConfigureAwait(false);
        return StructureRows.ToStructure(rows, palette, settings);
    }

    private static async Task<StructurePlan> PlanAsync(
        ReunionDbContext db, Guid universeId, StructureRows.Rows rows, UniverseStructure desired, CancellationToken ct)
    {
        var desiredViews = desired.Views.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
        var desiredTypes = desired.NodeTypes.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var desiredReferenceTypes = desired.ReferenceTypes.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var removedViews = rows.Views.Where(v => !v.IsArchived && !desiredViews.Contains(v.Key)).ToList();
        var removedTypes = rows.NodeTypes.Where(t => !t.IsArchived && !desiredTypes.Contains(t.Key)).ToList();
        var removedReferenceTypes = rows.ReferenceTypes.Where(t => !t.IsArchived && !desiredReferenceTypes.Contains(t.Key)).ToList();

        // Counts come from IDs only, never from content columns (A.13 rule 3), and from a function an administrator can call without access.
        var usage = await db.ReadStructureUsageAsync(universeId, ct).ConfigureAwait(false);
        var liveNodes = usage.LiveNodes;
        var liveReferences = usage.LiveLinks;

        // A kept type that was in a view and no longer is: its top-level nodes would be in no list.
        var desiredViewKeys = desired.Views.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
        var liveViewIds = rows.Views.Where(v => !v.IsArchived).Select(v => v.Id).ToHashSet();
        var unreached = new List<ArchivedItem>();
        foreach (var type in rows.NodeTypes.Where(t => !t.IsArchived && desiredTypes.Contains(t.Key)))
        {
            var wanted = desired.NodeTypes.Single(t => t.Key == type.Key);
            var wasShown = type.ViewId is { } v && liveViewIds.Contains(v);
            var isShown = wanted.ViewKey is { } k && desiredViewKeys.Contains(k);
            if (wasShown && !isShown && usage.TopLevelNodes.GetValueOrDefault(type.Id) is > 0 and var count)
            {
                unreached.Add(new ArchivedItem(type.Key, type.Name, count));
            }
        }

        if (removedViews.Count + removedTypes.Count + removedReferenceTypes.Count + unreached.Count == 0)
        {
            return new StructurePlan([], [], []);
        }

        return new StructurePlan(
            [.. removedViews.OrderBy(v => v.SortOrder).Select(v => new ArchivedItem(
                v.Key, v.Name, rows.NodeTypes.Where(t => t.ViewId == v.Id).Sum(t => liveNodes.GetValueOrDefault(t.Id))))],
            [.. removedTypes.OrderBy(t => t.SortOrder).Select(t => new ArchivedItem(t.Key, t.Name, liveNodes.GetValueOrDefault(t.Id)))],
            [.. removedReferenceTypes.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => new ArchivedItem(t.Key, t.Name, liveReferences.GetValueOrDefault(t.Id)))],
            unreached);
    }

    /// <summary>The edits that would break rows already written; each is refused with a message that names the type.</summary>
    private static async Task CheckRefusalsAsync(
        ReunionDbContext db, Guid universeId, StructureRows.Rows rows, UniverseStructure desired, CancellationToken ct)
    {
        var desiredTypes = desired.NodeTypes.ToDictionary(t => t.Key, StringComparer.Ordinal);
        var usage = await db.ReadStructureUsageAsync(universeId, ct).ConfigureAwait(false);
        var withNodes = usage.AnyNodes.Keys.ToHashSet();
        foreach (var type in rows.NodeTypes)
        {
            desiredTypes.TryGetValue(type.Key, out var wanted);
            if (wanted is null)
            {
                if (type.IsSystem && !type.IsArchived)
                {
                    throw new DataException(DataErrorCode.InvalidStructure, $"The system type {type.Name} can't be removed.");
                }

                continue;
            }

            if (wanted.SystemKey != type.SystemKey || wanted.IsSystem != type.IsSystem)
            {
                throw new DataException(DataErrorCode.InvalidStructure, $"The system key of {type.Name} can't be changed.");
            }

            // A document type's nodes each have a document from their first revision; turning documents on or off under them would
            // leave nodes without one, or documents no node shows.
            if (wanted.HasDocument != type.HasDocument && withNodes.Contains(type.Id))
            {
                throw new DataException(DataErrorCode.InvalidStructure, $"{type.PluralName} already exist, so whether they have a document can't be changed.");
            }
        }

        // Links are stored for the way a type reads (one row with the lower node ID first, or one per direction) and, for a timed
        // type, with dates; changing either under live links would reinterpret them.
        var linked = usage.AnyLinks.Keys.ToHashSet();
        var linkedLive = usage.LiveLinks.Keys.ToHashSet();
        var desiredReferenceTypes = desired.ReferenceTypes.ToDictionary(t => t.Key, StringComparer.Ordinal);
        foreach (var type in rows.ReferenceTypes)
        {
            if (!desiredReferenceTypes.TryGetValue(type.Key, out var wanted))
            {
                continue;
            }

            if (wanted.IsDirectional != type.IsDirectional && linked.Contains(type.Id))
            {
                throw new DataException(DataErrorCode.InvalidStructure, $"{type.Name} links already exist, so whether they read the same from both ends can't be changed.");
            }

            if (type.IsTimed && !wanted.IsTimed && linkedLive.Contains(type.Id))
            {
                throw new DataException(DataErrorCode.InvalidStructure, $"{type.Name} links already exist, so they can't stop having periods: their dates and repeats would be lost.");
            }
        }

        // A new type may not take the system key of an archived type that has a different key (the key is unique per universe).
        var existingKeys = rows.NodeTypes.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var added in desired.NodeTypes.Where(t => !existingKeys.Contains(t.Key) && t.SystemKey is not null))
        {
            if (rows.NodeTypes.Any(t => t.SystemKey == added.SystemKey))
            {
                throw new DataException(DataErrorCode.InvalidStructure, $"The system key '{added.SystemKey}' already belongs to another type of this universe.");
            }
        }
    }

    /// <summary>Matches rows with definitions by key: updates the present ones (un-archiving them), adds the new, archives the missing.</summary>
    private static Dictionary<string, TRow> Sync<TRow, TDef>(
        List<TRow> existing,
        IReadOnlyList<TDef> desired,
        Func<TRow, string> rowKey,
        Func<TDef, string> definitionKey,
        Func<TDef, TRow> create,
        Action<TRow, TDef> update,
        Action<TRow, bool> archive,
        Func<TRow, object> add)
    {
        var byKey = existing.ToDictionary(rowKey, StringComparer.Ordinal);
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in desired)
        {
            var key = definitionKey(definition);
            present.Add(key);
            if (!byKey.TryGetValue(key, out var row))
            {
                row = create(definition);
                _ = add(row);
                byKey[key] = row;
            }
            else
            {
                archive(row, false);
            }

            update(row, definition);
        }

        foreach (var (key, row) in byKey.Where(p => !present.Contains(p.Key)))
        {
            archive(row, true);
        }

        return byKey;
    }

    private void SyncChildRules(
        ReunionDbContext db, Guid universeId, List<NodeTypeChildRule> existing, IReadOnlyList<ChildRuleDefinition> desired, Dictionary<string, Guid> typeIds)
    {
        var byPair = existing.ToDictionary(r => (r.ParentNodeTypeId, r.ChildNodeTypeId));
        var present = new HashSet<(Guid, Guid)>();
        foreach (var d in desired)
        {
            var pair = (typeIds[d.ParentKey], typeIds[d.ChildKey]);
            present.Add(pair);
            if (!byPair.TryGetValue(pair, out var rule))
            {
                rule = new NodeTypeChildRule { Id = NewId(), UniverseId = universeId, ParentNodeTypeId = pair.Item1, ChildNodeTypeId = pair.Item2 };
                db.NodeTypeChildRules.Add(rule);
            }

            rule.IsArchived = false;
            rule.MinChildren = d.Min;
            rule.MaxChildren = d.Max;
            rule.AutoCreate = d.AutoCreate;
            rule.ChildrenOrdering = d.Ordering;
            rule.ChildDisplay = d.ChildDisplay;
            rule.CreateLabel = d.CreateLabel;
            rule.ColorHex = d.ColorHex;
            rule.Icon = d.Icon;
        }

        foreach (var (pair, rule) in byPair.Where(p => !present.Contains(p.Key)))
        {
            rule.IsArchived = true;
        }
    }

    private void SyncReferenceRules(
        ReunionDbContext db, Guid universeId, List<ReferenceTypeRule> existing, IReadOnlyList<ReferenceRuleDefinition> desired,
        Dictionary<string, Guid> referenceTypeIds, Dictionary<string, Guid> typeIds)
    {
        // A reference rule is identified by its three parts; a null source or target means "any type".
        var byTriple = existing.GroupBy(r => (r.ReferenceTypeId, r.SourceNodeTypeId, r.TargetNodeTypeId)).ToDictionary(g => g.Key, g => g.First());
        var present = new HashSet<(Guid, Guid?, Guid?)>();
        foreach (var d in desired)
        {
            var triple = (referenceTypeIds[d.ReferenceTypeKey], d.SourceTypeKey is { } s ? typeIds[s] : (Guid?)null, d.TargetTypeKey is { } t ? typeIds[t] : (Guid?)null);
            present.Add(triple);
            if (byTriple.TryGetValue(triple, out var rule))
            {
                rule.IsArchived = false;
            }
            else
            {
                db.ReferenceTypeRules.Add(new ReferenceTypeRule
                {
                    Id = NewId(), UniverseId = universeId, ReferenceTypeId = triple.Item1, SourceNodeTypeId = triple.Item2, TargetNodeTypeId = triple.Item3,
                });
            }
        }

        foreach (var rule in existing.Where(r => !present.Contains((r.ReferenceTypeId, r.SourceNodeTypeId, r.TargetNodeTypeId))))
        {
            rule.IsArchived = true;
        }
    }
}
