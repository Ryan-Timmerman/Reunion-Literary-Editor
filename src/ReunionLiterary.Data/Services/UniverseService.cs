using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Creating and listing universes, and reading a universe's structure (A.4 "Create universe", A.12).</summary>
public sealed class UniverseService(DataServiceDependencies deps, NodeService nodes) : DataServiceBase(deps)
{
    /// <summary>
    /// Creates a universe from a structure (A.4 "Create universe"): validates it (A.12), writes its
    /// configuration rows with fresh IDs, the tag palette and settings, and the root node.
    /// The current user becomes the owner. <c>templateId</c> and <c>fromUniverseId</c> are recorded
    /// as <c>CreatedFromTemplateId</c> / <c>CreatedFromUniverseId</c>, for information only.
    /// </summary>
    public async Task<UniverseSummary> CreateAsync(
        string name,
        UniverseStructure structure,
        string description = "",
        Guid? templateId = null,
        Guid? fromUniverseId = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        EnsureValid(structure);

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var created = AddUniverse(db, name, structure, description, templateId, fromUniverseId, WriteTime());
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return created.Summary;
    }

    /// <summary>Refuses a structure that breaks the A.12 rules.</summary>
    internal static void EnsureValid(UniverseStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var validation = structure.Validate();
        if (!validation.IsValid)
        {
            var errors = string.Join(" ", validation.Errors.Select(e => e.Message));
            throw new DataException(DataErrorCode.InvalidStructure, $"The structure isn't valid: {errors}");
        }
    }

    /// <summary>The rows <see cref="CreateAsync"/> adds, for a validated structure, at <paramref name="now"/>.</summary>
    /// <remarks>Also used by <see cref="ImportService"/>, which creates the universe in its own transaction at the legacy creation time.</remarks>
    internal CreatedUniverse AddUniverse(
        ReunionDbContext db, string name, UniverseStructure structure, string description, Guid? templateId, Guid? fromUniverseId, DateTime now)
    {
        var universeId = NewId();
        var rows = StructureRows.Materialize(structure, universeId, NewId);

        // The root node is created through the same code as every node, so its auto-create rules apply.
        var rules = UniverseRulesFor(rows);
        var root = nodes.AddNodeTree(db, rules, universeId, parentNodeId: null, rows.RootType, name, SortKey.Between(null, null), now, description);

        db.Universes.Add(new Universe
        {
            Id = universeId,
            OwnerUserId = UserId,
            RootNodeId = root.NodeId,
            CreatedFromTemplateId = templateId,
            CreatedFromUniverseId = fromUniverseId,
            CreatedAt = now,
            CreatedBy = UserId,
        });
        db.ReferenceTypes.AddRange(rows.ReferenceTypes);
        db.UniverseViews.AddRange(rows.Views);
        db.NodeTypes.AddRange(rows.NodeTypes);
        db.NodeTypeChildRules.AddRange(rows.ChildRules);
        db.ReferenceTypeRules.AddRange(rows.ReferenceRules);
        db.TagPalette.AddRange(structure.TagPalette.Select((color, slot) => new TagPaletteEntry
        {
            Id = NewId(),
            UniverseId = universeId,
            Slot = slot,
            ColorHex = color,
            ValidFrom = now,
            EditedBy = UserId,
        }));
        db.UniverseSettings.AddRange(structure.Settings.Select(s => new UniverseSetting
        {
            Id = NewId(),
            UniverseId = universeId,
            Key = s.Key,
            Value = s.Value,
            ValidFrom = now,
            EditedBy = UserId,
        }));

        return new CreatedUniverse(new UniverseSummary(universeId, root.NodeId, name, description, UserId, now), rows, rules);
    }

    /// <summary>Creates a universe from a stored template (F-110).</summary>
    public async Task<UniverseSummary> CreateFromTemplateAsync(Guid templateId, string name, string description = "", CancellationToken ct = default)
    {
        UniverseTemplate template;
        await using (var db = await OpenAsync(ct).ConfigureAwait(false))
        {
            template = await db.UniverseTemplates.AsNoTracking().SingleOrDefaultAsync(t => t.Id == templateId, ct).ConfigureAwait(false)
                ?? throw NotFound("template", templateId);
        }

        return await CreateAsync(name, TemplateService.ReadDefinition(template), description, templateId, fromUniverseId: null, ct).ConfigureAwait(false);
    }

    /// <summary>Creates a universe with a copy of another universe's structure, but none of its content (F-110).</summary>
    public async Task<UniverseSummary> CreateFromUniverseAsync(Guid sourceUniverseId, string name, string description = "", CancellationToken ct = default)
    {
        var structure = await GetStructureAsync(sourceUniverseId, ct).ConfigureAwait(false);
        return await CreateAsync(name, structure, description, templateId: null, sourceUniverseId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The universes the current user can see, sorted by name (in C#, A.13 rule 3). Archived universes
    /// are left out unless <paramref name="includeArchived"/> is set.
    /// </summary>
    /// <remarks>Checks access one universe at a time; Phase 6 replaces this with the access service's query form (W-03.10).</remarks>
    public async Task<IReadOnlyList<UniverseSummary>> ListAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await (
            from u in db.Universes.AsNoTracking()
            where includeArchived || u.ArchivedAt == null
            join r in db.NodeRevisions.Current() on u.RootNodeId equals r.NodeId
            select new { Universe = u, r.Name, r.Description }).ToListAsync(ct).ConfigureAwait(false);

        var visible = new List<UniverseSummary>();
        foreach (var row in rows)
        {
            try
            {
                await EnsureAsync(row.Universe.Id, UniverseRole.Viewer, ct).ConfigureAwait(false);
            }
            catch (UniverseAccessDeniedException)
            {
                continue;
            }

            var u = row.Universe;
            visible.Add(new UniverseSummary(u.Id, u.RootNodeId, Unprotect(u.Id, row.Name), Unprotect(u.Id, row.Description), u.OwnerUserId, u.CreatedAt, u.ArchivedAt));
        }

        return [.. visible.OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.Id)];
    }

    /// <summary>One universe, or <see cref="DataErrorCode.NotFound"/>.</summary>
    public async Task<UniverseSummary> GetAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var u = await db.Universes.AsNoTracking().SingleOrDefaultAsync(x => x.Id == universeId, ct).ConfigureAwait(false)
            ?? throw NotFound("universe", universeId);
        var root = await CurrentRevisionAsync(db, u.RootNodeId, ct).ConfigureAwait(false);
        return new UniverseSummary(u.Id, u.RootNodeId, Unprotect(u.Id, root.Name), Unprotect(u.Id, root.Description), u.OwnerUserId, u.CreatedAt, u.ArchivedAt);
    }

    /// <summary>
    /// Archives a universe (A.4 "Archive universe", Owner only): it leaves the universe list but keeps
    /// everything, and can be unarchived. Archiving an archived universe changes nothing.
    /// </summary>
    public Task ArchiveAsync(Guid universeId, CancellationToken ct = default) => SetArchivedAsync(universeId, archive: true, ct);

    /// <summary>Brings an archived universe back to the universe list (Owner only).</summary>
    public Task UnarchiveAsync(Guid universeId, CancellationToken ct = default) => SetArchivedAsync(universeId, archive: false, ct);

    /// <summary>
    /// Deletes a universe and every row that belongs to it (A.4 "Delete universe"). Server admins only;
    /// it can't be undone. This is the one hard delete (Q-13). On PostgreSQL the rows are removed
    /// logically: old row versions stay in the data files until vacuumed and in WAL and backups, so it
    /// is not a secure erase; SQLite makes no promise either.
    /// </summary>
    public async Task DeleteAsync(Guid universeId, CancellationToken ct = default)
    {
        if (!Deps.User.IsServerAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can delete a universe.");
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        if (!await db.Universes.AnyAsync(u => u.Id == universeId, ct).ConfigureAwait(false))
        {
            throw NotFound("universe", universeId);
        }

        // Rows that point at others go first: every foreign key is Restrict (A.1).
        await db.DocumentAutoSaves.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.DocumentVersionTags.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.NodeReferences.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.DocumentRevisions.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.NodeRevisions.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Nodes.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.NodeTypeChildRules.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ReferenceTypeRules.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.NodeTypes.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.UniverseViews.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.ReferenceTypes.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.UniverseSettings.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.TagPalette.Where(x => x.UniverseId == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);

        // Preferences that name the universe (A.2 UserPreferences: universe IDs in the Guid "D" format).
        var idText = universeId.ToString("D");
        var filterKey = $"BookFilter:{idText}";
        await db.UserPreferences.Where(p => p.Key == filterKey || (p.Key == "LastUniverseId" && p.Value == idText))
            .ExecuteDeleteAsync(ct).ConfigureAwait(false);

        await db.Universes.Where(x => x.Id == universeId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The universe's structure rows with their IDs, archived ones included: what the UI builds views
    /// and create menus from, and where node and reference writes get their type IDs.
    /// </summary>
    public async Task<UniverseStructureRows> GetStructureRowsAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (!await db.Universes.AnyAsync(u => u.Id == universeId, ct).ConfigureAwait(false))
        {
            throw NotFound("universe", universeId);
        }

        var rows = await StructureRows.LoadAsync(db, universeId, ct).ConfigureAwait(false);
        return new UniverseStructureRows(
            [.. rows.Views.OrderBy(v => v.SortOrder).ThenBy(v => v.Key, StringComparer.Ordinal)
                .Select(v => new ViewInfo(v.Id, v.Key, v.Name, v.Icon, v.SortOrder, v.Kind, v.FilterReferenceTypeId, v.IsArchived))],
            [.. rows.NodeTypes.OrderBy(t => t.SortOrder).ThenBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new NodeTypeInfo(
                    t.Id, t.Key, t.SystemKey, t.IsSystem, t.Name, t.PluralName, t.DefaultNewName, t.HasDocument, t.ViewId, t.SortOrder,
                    t.ColorHex, t.Icon, new Tag((TagShape)t.DefaultTagShape, t.DefaultTagFill, t.DefaultTagStroke, t.DefaultTagBackground),
                    t.ManuscriptRole, t.IsArchived))],
            [.. rows.ChildRules.OrderBy(r => r.Id)
                .Select(r => new ChildRuleInfo(
                    r.Id, r.ParentNodeTypeId, r.ChildNodeTypeId, r.MinChildren, r.MaxChildren, r.AutoCreate, r.ChildrenOrdering,
                    r.ChildDisplay, r.CreateLabel, r.ColorHex, r.Icon))],
            [.. rows.ReferenceTypes.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new ReferenceTypeInfo(t.Id, t.Key, t.SystemKey, t.Name, t.ForwardLabel, t.ReverseLabel, t.ColorHex, t.Icon, t.IsArchived))],
            [.. rows.ReferenceRules.OrderBy(r => r.Id)
                .Select(r => new ReferenceRuleInfo(r.Id, r.ReferenceTypeId, r.SourceNodeTypeId, r.TargetNodeTypeId))]);
    }

    private async Task SetArchivedAsync(Guid universeId, bool archive, CancellationToken ct)
    {
        await EnsureAsync(universeId, UniverseRole.Owner, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (!await db.Universes.AnyAsync(u => u.Id == universeId, ct).ConfigureAwait(false))
        {
            throw NotFound("universe", universeId);
        }

        if (archive)
        {
            DateTime? now = UtcTime.Now(Deps.Clock);
            Guid? userId = UserId;
            await db.Universes.Where(u => u.Id == universeId && u.ArchivedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.ArchivedAt, now).SetProperty(u => u.ArchivedBy, userId), ct).ConfigureAwait(false);
        }
        else
        {
            await db.Universes.Where(u => u.Id == universeId && u.ArchivedAt != null)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.ArchivedAt, (DateTime?)null).SetProperty(u => u.ArchivedBy, (Guid?)null), ct)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The universe's structure as a <see cref="UniverseStructure"/> (A.12), with its current tag
    /// palette and settings as the defaults: for creating a universe like it or saving it as a template.
    /// </summary>
    public async Task<UniverseStructure> GetStructureAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (!await db.Universes.AnyAsync(u => u.Id == universeId, ct).ConfigureAwait(false))
        {
            throw NotFound("universe", universeId);
        }

        var rows = await StructureRows.LoadAsync(db, universeId, ct).ConfigureAwait(false);
        var palette = await db.TagPalette.AsNoTracking().Current().Where(p => p.UniverseId == universeId)
            .OrderBy(p => p.Slot).Select(p => p.ColorHex).ToListAsync(ct).ConfigureAwait(false);
        var settings = await db.UniverseSettings.AsNoTracking().Current().Where(s => s.UniverseId == universeId)
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct).ConfigureAwait(false);
        return StructureRows.ToStructure(rows, palette, settings);
    }

    private static UniverseRules UniverseRulesFor(StructureRows.Rows rows) => UniverseRules.From(rows.NodeTypes, rows.ChildRules);
}

/// <summary>A universe added to a context but not saved yet: its summary, configuration rows and rules.</summary>
internal sealed record CreatedUniverse(UniverseSummary Summary, StructureRows.Rows Rows, UniverseRules Rules);
