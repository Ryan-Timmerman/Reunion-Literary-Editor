using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Reading nodes now or at any past time (A.5, F-108). Every method takes <c>at</c>: null means
/// current; a UTC time resolves every row at that same time, so parents, names and order are
/// consistent within the snapshot (design goal 1).
/// </summary>
/// <remarks>
/// Lists come back in sibling order (A.5): <c>Sort</c> ordinally, then <c>NodeId</c>. Alphabetical
/// child rules are applied by the caller, in C# (A.13 rule 3).
/// </remarks>
public sealed class SnapshotService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>A node's revision at <paramref name="at"/>, including a tombstone; null if the node didn't exist then.</summary>
    public async Task<NodeSnapshot?> GetNodeAsync(Guid nodeId, DateTime? at = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var revision = await db.NodeRevisions.AsNoTracking().AsOf(at).SingleOrDefaultAsync(r => r.NodeId == nodeId, ct).ConfigureAwait(false);
        return revision is null ? null : ToSnapshot(revision, node.NodeTypeId);
    }

    /// <summary>The live children of a node at <paramref name="at"/>.</summary>
    public async Task<IReadOnlyList<NodeSnapshot>> GetChildrenAsync(Guid parentNodeId, DateTime? at = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var parent = await FindNodeAsync(db, parentNodeId, ct).ConfigureAwait(false);
        await EnsureAsync(parent.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        return await LoadAsync(db, db.NodeRevisions.AsNoTracking().AsOf(at).Where(r => r.ParentNodeId == parentNodeId && !r.IsDeleted), ct).ConfigureAwait(false);
    }

    /// <summary>Every live node of a universe at <paramref name="at"/>, flat (A.5 "live nodes at @t").</summary>
    public async Task<IReadOnlyList<NodeSnapshot>> GetUniverseNodesAsync(Guid universeId, DateTime? at = null, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await LoadAsync(db, db.NodeRevisions.AsNoTracking().AsOf(at).Where(r => r.UniverseId == universeId && !r.IsDeleted), ct).ConfigureAwait(false);
    }

    /// <summary>The live nodes of one type at <paramref name="at"/>, wherever they are (e.g. a concept list, F-21).</summary>
    public async Task<IReadOnlyList<NodeSnapshot>> GetNodesOfTypeAsync(Guid universeId, Guid nodeTypeId, DateTime? at = null, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var revisions =
            from r in db.NodeRevisions.AsNoTracking().AsOf(at)
            join n in db.Nodes on r.NodeId equals n.Id
            where n.UniverseId == universeId && n.NodeTypeId == nodeTypeId && !r.IsDeleted
            select r;
        return await LoadAsync(db, revisions, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// A node and its live descendants at <paramref name="at"/>, depth-first with siblings in order
    /// (A.5 recursive CTE). Empty if the node wasn't live then.
    /// </summary>
    public async Task<IReadOnlyList<TreeNode>> GetSubtreeAsync(Guid rootNodeId, DateTime? at = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var root = await FindNodeAsync(db, rootNodeId, ct).ConfigureAwait(false);
        await EnsureAsync(root.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);

        var rows = await TreeQuery.SubtreeAsync(db, rootNodeId, at, ct).ConfigureAwait(false);
        var revisionIds = rows.Select(r => r.RevisionId).ToList();
        var nodes = InSiblingOrder(await IdChunks.LoadAsync(revisionIds, chunk =>
            LoadUnorderedAsync(db, db.NodeRevisions.AsNoTracking().Where(r => chunk.Contains(r.Id)), ct)).ConfigureAwait(false));
        var depths = rows.ToDictionary(r => r.RevisionId, r => r.Depth);
        var children = nodes.Where(n => n.NodeId != rootNodeId).ToLookup(n => n.ParentNodeId);

        var result = new List<TreeNode>(nodes.Count);
        var stack = new Stack<NodeSnapshot>(nodes.Where(n => n.NodeId == rootNodeId));
        while (stack.TryPop(out var node))
        {
            result.Add(new TreeNode(node, depths[node.RevisionId]));

            // Push in reverse so the first sibling is visited first; nodes are already in sibling order.
            foreach (var child in children[node.NodeId].Reverse())
            {
                stack.Push(child);
            }
        }

        return result;
    }

    /// <summary>Every metadata revision of a node, oldest first, including tombstones (F-47, F-92).</summary>
    public async Task<IReadOnlyList<NodeSnapshot>> GetHistoryAsync(Guid nodeId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var revisions = await db.NodeRevisions.AsNoTracking().Where(r => r.NodeId == nodeId).ToListAsync(ct).ConfigureAwait(false);
        return [.. revisions.OrderBy(r => r.ValidFrom).Select(r => ToSnapshot(r, node.NodeTypeId))];
    }

    /// <summary>The delete log (F-91): every tombstone revision in the universe, newest first.</summary>
    public async Task<IReadOnlyList<DeleteLogEntry>> GetDeleteLogAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await (
            from r in db.NodeRevisions.AsNoTracking()
            join n in db.Nodes on r.NodeId equals n.Id
            where r.UniverseId == universeId && r.IsDeleted
            select new { Revision = r, n.NodeTypeId }).ToListAsync(ct).ConfigureAwait(false);
        return [.. rows
            .Select(x => new DeleteLogEntry(x.Revision.NodeId, x.NodeTypeId, Unprotect(universeId, x.Revision.Name), x.Revision.ValidFrom, x.Revision.EditedBy))
            .OrderByDescending(e => e.DeletedAt)
            .ThenBy(e => e.NodeId)];
    }

    /// <summary>
    /// The edit timeline (F-108.2): every moment the universe changed, UTC, oldest first, without duplicates. These are the
    /// distinct <c>ValidFrom</c> of node and document revisions and references, plus the moment a reference was ended (removing a
    /// link changes what a snapshot shows, though it adds no revision). Reading the universe at any of these times gives the state
    /// right after that change, so they are the points worth stepping between.
    /// </summary>
    public async Task<IReadOnlyList<DateTime>> GetEditTimelineAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var times = new SortedSet<DateTime>();
        times.UnionWith(await db.NodeRevisions.AsNoTracking().Where(r => r.UniverseId == universeId).Select(r => r.ValidFrom).Distinct().ToListAsync(ct).ConfigureAwait(false));
        times.UnionWith(await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId).Select(r => r.ValidFrom).Distinct().ToListAsync(ct).ConfigureAwait(false));
        times.UnionWith(await db.NodeReferences.AsNoTracking().Where(r => r.UniverseId == universeId).Select(r => r.ValidFrom).Distinct().ToListAsync(ct).ConfigureAwait(false));
        times.UnionWith(await db.NodeReferences.AsNoTracking().Where(r => r.UniverseId == universeId && r.ValidTo != null).Select(r => r.ValidTo!.Value).Distinct().ToListAsync(ct).ConfigureAwait(false));
        return [.. times.Select(t => DateTime.SpecifyKind(t, DateTimeKind.Utc))];
    }

    /// <summary>
    /// The delete log as the viewer shows it (F-91): one entry per delete action, newest first. Deleting a node tombstones it and every
    /// live descendant at one timestamp (A.4), so tombstones with the same <c>ValidFrom</c> whose parent chain leads to a tombstone
    /// with no tombstoned parent at that time are one action, and that top node is its entry. Undelete (W-10) restores exactly such a group,
    /// so an entry is also what can be restored. An entry whose top tombstone has been closed was restored (by the revision that closed it).
    /// </summary>
    public async Task<IReadOnlyList<DeleteAction>> GetDeleteActionsAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = (await (
            from r in db.NodeRevisions.AsNoTracking()
            join n in db.Nodes on r.NodeId equals n.Id
            where r.UniverseId == universeId && r.IsDeleted
            select new Tombstone(r.NodeId, n.NodeTypeId, r.Name, r.ParentNodeId, r.ValidFrom, r.ValidTo, r.EditedBy, r.AgentTokenId)).ToListAsync(ct).ConfigureAwait(false));

        // The nodes tombstoned at each moment, to tell a top node from something that went with its parent.
        var byTime = rows.GroupBy(r => r.ValidFrom).ToDictionary(g => g.Key, g => g.ToDictionary(r => r.NodeId));
        var tops = new List<Tombstone>();
        var inside = new Dictionary<(DateTime At, Guid Top), List<Tombstone>>();
        foreach (var row in rows)
        {
            var group = byTime[row.ValidFrom];
            var top = row;
            for (var depth = 0; top.ParentNodeId is { } parent && group.TryGetValue(parent, out var up) && depth < TreeQuery.MaxDepth; depth++)
            {
                top = up;
            }

            if (top.NodeId == row.NodeId)
            {
                tops.Add(row);
            }
            else
            {
                (inside.TryGetValue((row.ValidFrom, top.NodeId), out var list) ? list : inside[(row.ValidFrom, top.NodeId)] = []).Add(row);
            }
        }

        // The revision that closed a top tombstone is the undelete: its time and its author.
        var closed = tops.Where(t => t.ValidTo is not null).Select(t => t.NodeId).ToList();
        var restores = (await IdChunks.LoadAsync(closed, chunk =>
                db.NodeRevisions.AsNoTracking().Where(r => chunk.Contains(r.NodeId) && !r.IsDeleted).Select(r => new { r.NodeId, r.ValidFrom, r.EditedBy, r.AgentTokenId }).ToListAsync(ct)).ConfigureAwait(false))
            .ToLookup(r => r.NodeId);

        return [.. tops
            .Select(t =>
            {
                var restore = t.ValidTo is { } closedAt ? restores[t.NodeId].FirstOrDefault(r => r.ValidFrom == closedAt) : null;
                var items = inside.TryGetValue((t.ValidFrom, t.NodeId), out var list) ? list : [];
                return new DeleteAction(
                    t.NodeId, t.NodeTypeId, Unprotect(universeId, t.Name), t.ParentNodeId, t.ValidFrom, t.EditedBy,
                    t.ValidTo, restore?.EditedBy,
                    [.. items.Select(i => new DeletedItem(i.NodeId, i.NodeTypeId, Unprotect(universeId, i.Name), i.ParentNodeId))],
                    t.AgentTokenId, restore?.AgentTokenId);
            })
            .OrderByDescending(a => a.DeletedAt)
            .ThenBy(a => a.NodeId)];
    }

    private sealed record Tombstone(Guid NodeId, Guid NodeTypeId, string Name, Guid? ParentNodeId, DateTime ValidFrom, DateTime? ValidTo, Guid EditedBy, Guid? AgentTokenId);

    /// <summary>Loads revisions with their node types, unprotected and in sibling order.</summary>
    private async Task<List<NodeSnapshot>> LoadAsync(ReunionDbContext db, IQueryable<NodeRevision> revisions, CancellationToken ct) =>
        InSiblingOrder(await LoadUnorderedAsync(db, revisions, ct).ConfigureAwait(false));

    private async Task<List<NodeSnapshot>> LoadUnorderedAsync(ReunionDbContext db, IQueryable<NodeRevision> revisions, CancellationToken ct)
    {
        var rows = await (
            from r in revisions
            join n in db.Nodes on r.NodeId equals n.Id
            select new { Revision = r, n.NodeTypeId }).ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.Select(x => ToSnapshot(x.Revision, x.NodeTypeId))];
    }

    /// <summary>Sibling order (A.5): <c>Sort</c> ordinally, then <c>NodeId</c>.</summary>
    private static List<NodeSnapshot> InSiblingOrder(IEnumerable<NodeSnapshot> nodes) =>
        [.. nodes.OrderBy(n => n.Sort, SortKey.Comparer).ThenBy(n => n.NodeId)];
}
