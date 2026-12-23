using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Search;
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
        EnsurePersonCreates();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        return await CreateInAsync(db, tx, name, structure, description, templateId, fromUniverseId, WriteTime(), alsoWrite: null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a universe from one of the user's structure designs (W-14.12) and marks the design used, in one transaction, so a design
    /// makes one universe and a failure leaves it unused. <paramref name="expectedVersion"/> is the version the user looked at: if an agent
    /// revised the design since, it is refused. <paramref name="editedStructure"/> is the design after the user's own changes.
    /// </summary>
    public async Task<UniverseSummary> CreateFromDesignAsync(
        Guid designId,
        int expectedVersion,
        string name,
        string description = "",
        UniverseStructure? editedStructure = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(description);
        EnsurePersonCreates();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DataException(DataErrorCode.Invalid, "A universe needs a name.");
        }

        var userId = UserId;
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var design = await db.Set<StructureDesign>().AsNoTracking().SingleOrDefaultAsync(d => d.Id == designId && d.UserId == userId, ct).ConfigureAwait(false)
            ?? throw NotFound("design", designId);
        StructureDesignService.EnsureUnused(design);
        if (design.Version != expectedVersion)
        {
            throw StructureDesignService.Revised();
        }

        var structure = editedStructure ?? StructureDesignService.ReadDefinition(design);
        EnsureValid(structure);
        var now = WriteTime(design.UpdatedAt);
        return await CreateInAsync(db, tx, name.Trim(), structure, description, templateId: null, fromUniverseId: null, now, async universeId =>
        {
            // The checks above read a snapshot; this one holds, because it locks the row: a second create or a save waits, then finds nothing.
            var marked = await db.Set<StructureDesign>()
                .Where(d => d.Id == designId && d.UserId == userId && d.Version == expectedVersion && d.UsedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.UsedAt, (DateTime?)now).SetProperty(d => d.UniverseId, (Guid?)universeId), ct)
                .ConfigureAwait(false);
            if (marked != 1)
            {
                throw StructureDesignService.Revised();
            }
        }, ct).ConfigureAwait(false);
    }

    // Only a person creates a universe: never an agent (W-14.4, W-14.12), nor a visitor who hasn't signed in.
    private void EnsurePersonCreates()
    {
        if (Deps.User.IsGuest)
        {
            throw new UniverseAccessDeniedException("Sign in to create a universe.");
        }

        if (Deps.User.AgentTokenId is not null)
        {
            throw new UniverseAccessDeniedException("An agent can't create a universe.");
        }
    }

    // The body every creation shares, inside the caller's transaction, which it commits.
    private async Task<UniverseSummary> CreateInAsync(
        ReunionDbContext db, IDbContextTransaction tx, string name, UniverseStructure structure, string description, Guid? templateId,
        Guid? fromUniverseId, DateTime now, Func<Guid, Task>? alsoWrite, CancellationToken ct)
    {
        var created = AddUniverse(db, name, structure, description, templateId, fromUniverseId, now);
        if (alsoWrite is not null)
        {
            await alsoWrite(created.Summary.Id).ConfigureAwait(false);
        }

        await SaveAsync(db, ct).ConfigureAwait(false);

        // The owner's row in UniverseAccess goes in with the universe (A.2: recomputed in the same transaction).
        var changes = await Deps.AccessIndex.RecomputeUniversesAsync(db, [created.Summary.Id], ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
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
            AdminLabel = name, // what server admins see (Q-12); the owner can change or clear it in the settings
            SearchIndexVersion = SearchText.IndexVersion, // its index is written by this same save, with the current pipeline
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

        return new CreatedUniverse(new UniverseSummary(universeId, root.NodeId, name, description, UserId, now, Role: UniverseRole.Owner), rows, rules);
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
    /// <remarks>
    /// Asks the access service for the universes the user can read in one read (W-03.10), and falls back to checking one
    /// at a time for an access service that can't list them.
    /// </remarks>
    public async Task<IReadOnlyList<UniverseSummary>> ListAsync(bool includeArchived = false, CancellationToken ct = default)
    {
        var scope = await Deps.Access.GetScopeAsync(ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var query =
            from u in db.Universes.AsNoTracking()
            where includeArchived || u.ArchivedAt == null
            join r in db.NodeRevisions.Current() on u.RootNodeId equals r.NodeId
            select new { Universe = u, r.Name, r.Description };
        if (scope is { IsEverything: false })
        {
            var readable = scope.ReadableIds();
            query = query.Where(row => readable.Contains(row.Universe.Id));
        }

        var rows = await query.ToListAsync(ct).ConfigureAwait(false);
        var ownerIds = rows.Select(r => r.Universe.OwnerUserId).Distinct().ToList();
        var ownerNames = await db.Users.AsNoTracking().Where(o => ownerIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.DisplayName, ct).ConfigureAwait(false);
        var visible = new List<UniverseSummary>();
        foreach (var row in rows)
        {
            var role = UniverseRole.Owner;
            if (scope is null)
            {
                try
                {
                    await EnsureAsync(row.Universe.Id, UniverseRole.Viewer, ct).ConfigureAwait(false);
                }
                catch (UniverseAccessDeniedException)
                {
                    continue;
                }
            }
            else
            {
                role = scope.RoleIn(row.Universe.Id);
            }

            var u = row.Universe;
            visible.Add(new UniverseSummary(u.Id, u.RootNodeId, Unprotect(u.Id, row.Name), Unprotect(u.Id, row.Description), u.OwnerUserId, u.CreatedAt, u.ArchivedAt, role, ownerNames.GetValueOrDefault(u.OwnerUserId, string.Empty)));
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
        var role = await Deps.Access.GetRoleAsync(universeId, ct).ConfigureAwait(false);
        return new UniverseSummary(u.Id, u.RootNodeId, Unprotect(u.Id, root.Name), Unprotect(u.Id, root.Description), u.OwnerUserId, u.CreatedAt, u.ArchivedAt, role);
    }

    /// <summary>
    /// Renames a universe and changes its description (Q-14, Manager role). The name is the root node's,
    /// so this writes a new root revision; <paramref name="expectedRootRevisionId"/> is the one the user
    /// edited, as for any node edit (W-04.6). The tag is kept.
    /// </summary>
    public async Task<UniverseSummary> RenameAsync(
        Guid universeId, Guid expectedRootRevisionId, string name, string description, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(description);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DataException(DataErrorCode.Invalid, "A universe needs a name.");
        }

        // Checked before the revision is read, so nothing about it leaks to someone without the role.
        await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        Tag tag;
        await using (var db = await OpenAsync(ct).ConfigureAwait(false))
        {
            var revision = await db.NodeRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == expectedRootRevisionId, ct).ConfigureAwait(false)
                ?? throw NotFound("revision", expectedRootRevisionId);
            tag = new Tag((TagShape)revision.TagShape, revision.TagFill, revision.TagStroke, revision.TagBackground);
        }

        await nodes.ReviseAsync(expectedRootRevisionId, new NodeEdit(name.Trim(), description, tag), universeId, ct).ConfigureAwait(false);
        return await GetAsync(universeId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// What the dashboard shows per universe (F-06): its manuscript words (live documents of types whose
    /// manuscript role is Text, inside a live node whose role is Manuscript: what an export would contain;
    /// null if the structure has no Text type), the words in all its live documents, how many live nodes
    /// of each type it has, and when anything in it last changed. Universes the user can't view are left out.
    /// </summary>
    /// <remarks>Reads IDs, types and the stored <c>WordCount</c> column, never content (A.13 rule 3).</remarks>
    public async Task<IReadOnlyDictionary<Guid, UniverseActivity>> GetActivityAsync(IEnumerable<Guid> universeIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(universeIds);
        var ids = new List<Guid>();
        foreach (var id in universeIds.Distinct())
        {
            try
            {
                await EnsureAsync(id, UniverseRole.Viewer, ct).ConfigureAwait(false);
                ids.Add(id);
            }
            catch (UniverseAccessDeniedException)
            {
            }
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var liveNodes = await IdChunks.LoadAsync(ids, chunk => (
                from r in db.NodeRevisions.Current()
                join n in db.Nodes on r.NodeId equals n.Id
                where chunk.Contains(r.UniverseId) && !r.IsDeleted
                select new { r.UniverseId, r.NodeId, r.ParentNodeId, n.NodeTypeId }).ToListAsync(ct)).ConfigureAwait(false);
        var documents = await IdChunks.LoadAsync(ids, chunk => db.DocumentRevisions.Current()
            .Where(d => chunk.Contains(d.UniverseId))
            .Select(d => new { d.NodeId, d.WordCount }).ToListAsync(ct)).ConfigureAwait(false);
        var types = await IdChunks.LoadAsync(ids, chunk => db.NodeTypes.AsNoTracking()
            .Where(t => chunk.Contains(t.UniverseId))
            .ToListAsync(ct)).ConfigureAwait(false);
        var views = await IdChunks.LoadAsync(ids, chunk => db.UniverseViews.AsNoTracking()
            .Where(v => chunk.Contains(v.UniverseId))
            .ToListAsync(ct)).ConfigureAwait(false);
        var childRules = await IdChunks.LoadAsync(ids, chunk => db.NodeTypeChildRules.AsNoTracking()
            .Where(r => chunk.Contains(r.UniverseId))
            .ToListAsync(ct)).ConfigureAwait(false);

        // Latest change: the newest revision of a node or a document. (SQLite's fixed-width UTC text sorts like the time.)
        var nodeTimes = await IdChunks.LoadAsync(ids, chunk => db.NodeRevisions.AsNoTracking()
            .Where(r => chunk.Contains(r.UniverseId))
            .GroupBy(r => r.UniverseId)
            .Select(g => new { UniverseId = g.Key, Latest = g.Max(r => r.ValidFrom) }).ToListAsync(ct)).ConfigureAwait(false);
        var documentTimes = await IdChunks.LoadAsync(ids, chunk => db.DocumentRevisions.AsNoTracking()
            .Where(r => chunk.Contains(r.UniverseId))
            .GroupBy(r => r.UniverseId)
            .Select(g => new { UniverseId = g.Key, Latest = g.Max(r => r.ValidFrom) }).ToListAsync(ct)).ConfigureAwait(false);

        var words = documents.ToDictionary(d => d.NodeId, d => d.WordCount);
        var typesById = types.ToDictionary(t => t.Id);
        var result = new Dictionary<Guid, UniverseActivity>();
        foreach (var id in ids)
        {
            var nodes = liveNodes.Where(n => n.UniverseId == id).ToList();
            var parents = nodes.ToDictionary(n => n.NodeId, n => n.ParentNodeId);
            var typeOf = nodes.ToDictionary(n => n.NodeId, n => typesById[n.NodeTypeId]);

            // A live node's ancestors are live (deleting a node deletes its subtree), so walking up stays in the tree.
            bool InManuscript(Guid nodeId)
            {
                for (var at = parents[nodeId]; at is { } parent && typeOf.TryGetValue(parent, out var type); at = parents[parent])
                {
                    if (type.ManuscriptRole == ManuscriptRole.Manuscript)
                    {
                        return true;
                    }
                }

                return false;
            }

            var hasText = types.Any(t => t.UniverseId == id && t.ManuscriptRole == ManuscriptRole.Text);
            int? manuscriptWords = hasText
                ? nodes.Where(n => typeOf[n.NodeId].ManuscriptRole == ManuscriptRole.Text && InManuscript(n.NodeId))
                    .Sum(n => words.GetValueOrDefault(n.NodeId))
                : null;
            var totalWords = nodes.Sum(n => words.GetValueOrDefault(n.NodeId));

            var viewOrder = HomeViewOrder(
                types.Where(t => t.UniverseId == id).ToList(),
                views.Where(v => v.UniverseId == id).ToList(),
                childRules.Where(r => r.UniverseId == id).ToList());
            var tallies = nodes
                .GroupBy(n => n.NodeTypeId)
                .Select(g => typesById[g.Key])
                .Where(t => t.SystemKey != UniverseStructure.UniverseSystemKey)
                .OrderBy(t => viewOrder.GetValueOrDefault(t.Id, int.MaxValue))
                .ThenBy(t => t.HasDocument)
                .ThenBy(t => t.SortOrder)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .Select(t =>
                {
                    var ofType = nodes.Where(n => n.NodeTypeId == t.Id).ToList();
                    return new NodeTypeTally(t.Id, t.Name, t.PluralName, t.ColorHex, ofType.Count, ofType.Sum(n => words.GetValueOrDefault(n.NodeId)), t.HasDocument);
                })
                .ToList();

            var latest = nodeTimes.Where(t => t.UniverseId == id).Select(t => (DateTime?)t.Latest)
                .Concat(documentTimes.Where(t => t.UniverseId == id).Select(t => (DateTime?)t.Latest))
                .Max();
            result[id] = new UniverseActivity(manuscriptWords, totalWords, latest, tallies);
        }

        return result;
    }

    /// <summary>
    /// The place of each type's view among the universe's views, so the dashboard lists types the way the views
    /// show them: a type with a view is in that view; a nested type is in the first view (by view order) whose
    /// tree reaches it through child rules. Types no view reaches have no entry.
    /// </summary>
    private static Dictionary<Guid, int> HomeViewOrder(List<NodeType> types, List<UniverseView> views, List<NodeTypeChildRule> rules)
    {
        var order = new Dictionary<Guid, int>();
        var children = rules.ToLookup(r => r.ParentNodeTypeId, r => r.ChildNodeTypeId);
        var position = 0;
        foreach (var view in views.OrderBy(v => v.SortOrder))
        {
            var pending = new Queue<Guid>(types.Where(t => t.ViewId == view.Id).OrderBy(t => t.SortOrder).Select(t => t.Id));
            while (pending.TryDequeue(out var typeId))
            {
                if (order.TryAdd(typeId, position))
                {
                    foreach (var child in children[typeId])
                    {
                        pending.Enqueue(child);
                    }
                }
            }

            position++;
        }

        return order;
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
        if (!IsPersonAdmin)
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

        var idText = universeId.ToString("D");
        var filterKey = PreferenceKeys.BookFilter(universeId);
        var viewKey = PreferenceKeys.LastView(universeId);
        var selectionPrefix = PreferenceKeys.LastSelectionPrefix(universeId);

        // The server deletes inside the database, past the policies that hide the rows from an administrator (A.11).
        if (db.Model.FindEntityType(typeof(UniverseAccessRow)) is not null)
        {
            // Everyone who had access is told once the rows are gone (W-03.8), so their open pages don't keep a deleted universe.
            var holders = await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
            if (await db.TryDeleteUniverseRowsAsync(universeId, filterKey, viewKey, selectionPrefix, PreferenceKeys.LastUniverseId, ct).ConfigureAwait(false))
            {
                await tx.CommitAsync(ct).ConfigureAwait(false);
                Deps.AccessEvents.Raise([.. holders.Select(r => new AccessChange(universeId, r.UserId, r.Role, UniverseRole.None))]);
                return;
            }
        }
        else if (await db.TryDeleteUniverseRowsAsync(universeId, filterKey, viewKey, selectionPrefix, PreferenceKeys.LastUniverseId, ct).ConfigureAwait(false))
        {
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return;
        }

        // Rows that point at others go first: every foreign key is Restrict (A.1).
        await db.DeleteSearchRowsAsync(universeId, ct).ConfigureAwait(false);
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
        await db.UserPreferences.Where(p =>
                p.Key == filterKey || p.Key == viewKey || p.Key.StartsWith(selectionPrefix)
                || (p.Key == PreferenceKeys.LastUniverseId && p.Value == idText))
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
                    t.ManuscriptRole, t.IsArchived, t.DateMode))],
            [.. rows.ChildRules.OrderBy(r => r.Id)
                .Select(r => new ChildRuleInfo(
                    r.Id, r.ParentNodeTypeId, r.ChildNodeTypeId, r.MinChildren, r.MaxChildren, r.AutoCreate, r.ChildrenOrdering,
                    r.ChildDisplay, r.CreateLabel, r.ColorHex, r.Icon, r.IsArchived))],
            [.. rows.ReferenceTypes.OrderBy(t => t.Key, StringComparer.Ordinal)
                .Select(t => new ReferenceTypeInfo(t.Id, t.Key, t.SystemKey, t.Name, t.ForwardLabel, t.ReverseLabel, t.ColorHex, t.Icon, t.IsArchived, t.IsDirectional, t.IsTimed))],
            [.. rows.ReferenceRules.OrderBy(r => r.Id)
                .Select(r => new ReferenceRuleInfo(r.Id, r.ReferenceTypeId, r.SourceNodeTypeId, r.TargetNodeTypeId, r.IsArchived))]);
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
