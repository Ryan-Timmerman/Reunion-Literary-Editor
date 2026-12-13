using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Raw-SQL and sibling helpers shared by the node services.</summary>
internal static class TreeQuery
{
    /// <summary>Stops a corrupt parent chain from recursing forever.</summary>
    public const int MaxDepth = 10_000;

    /// <summary>A row of the A.5 subtree query: one revision ID and its depth below the root.</summary>
    public sealed class SubtreeRow
    {
        public Guid RevisionId { get; set; }
        public int Depth { get; set; }
    }

    /// <summary>A live child of a node, with what ordering and the child rules need.</summary>
    public sealed record Sibling(Guid NodeId, Guid NodeTypeId, string Sort);

    /// <summary>
    /// The A.5 subtree query: the live (non-deleted) revisions under <paramref name="rootNodeId"/>
    /// at <paramref name="at"/> (or current), including the root, via a recursive CTE that works on
    /// SQLite and PostgreSQL. Returns IDs and depths only: timestamps and content columns are
    /// loaded afterwards through LINQ, so value converters and <c>IContentProtector</c> apply (A.13).
    /// </summary>
    public static async Task<List<SubtreeRow>> SubtreeAsync(ReunionDbContext db, Guid rootNodeId, DateTime? at, CancellationToken ct)
    {
        if (at is not { } t)
        {
            return await db.Database.SqlQuery<SubtreeRow>($"""
                WITH RECURSIVE tree ("RevisionId", "NodeId", "Depth") AS (
                    SELECT r."Id", r."NodeId", 0
                    FROM "NodeRevisions" AS r
                    WHERE r."NodeId" = {rootNodeId} AND r."ValidTo" IS NULL AND NOT r."IsDeleted"
                    UNION ALL
                    SELECT c."Id", c."NodeId", tree."Depth" + 1
                    FROM "NodeRevisions" AS c
                    JOIN tree ON c."ParentNodeId" = tree."NodeId"
                    WHERE c."ValidTo" IS NULL AND NOT c."IsDeleted" AND tree."Depth" < {MaxDepth}
                )
                SELECT "RevisionId", "Depth" FROM tree
                """).ToListAsync(ct).ConfigureAwait(false);
        }

        Core.Time.UtcTime.EnsureUtc(t);
        var time = db.ToDbTimestamp(t);
        return await db.Database.SqlQuery<SubtreeRow>($"""
            WITH RECURSIVE tree ("RevisionId", "NodeId", "Depth") AS (
                SELECT r."Id", r."NodeId", 0
                FROM "NodeRevisions" AS r
                WHERE r."NodeId" = {rootNodeId}
                  AND r."ValidFrom" <= {time} AND (r."ValidTo" IS NULL OR r."ValidTo" > {time}) AND NOT r."IsDeleted"
                UNION ALL
                SELECT c."Id", c."NodeId", tree."Depth" + 1
                FROM "NodeRevisions" AS c
                JOIN tree ON c."ParentNodeId" = tree."NodeId"
                WHERE c."ValidFrom" <= {time} AND (c."ValidTo" IS NULL OR c."ValidTo" > {time}) AND NOT c."IsDeleted"
                  AND tree."Depth" < {MaxDepth}
            )
            SELECT "RevisionId", "Depth" FROM tree
            """).ToListAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The current live children of a node, in sibling order (A.5: <c>Sort</c>, then <c>NodeId</c>).</summary>
    public static async Task<List<Sibling>> LiveChildrenAsync(ReunionDbContext db, Guid parentNodeId, CancellationToken ct)
    {
        var children = await (
            from r in db.NodeRevisions.Current()
            where r.ParentNodeId == parentNodeId && !r.IsDeleted
            join n in db.Nodes on r.NodeId equals n.Id
            select new Sibling(r.NodeId, n.NodeTypeId, r.Sort)).ToListAsync(ct).ConfigureAwait(false);
        return [.. children.OrderBy(c => c.Sort, SortKey.Comparer).ThenBy(c => c.NodeId)];
    }

    /// <summary>
    /// The sort key that places a node at <paramref name="position"/> among <paramref name="siblings"/>
    /// (in sibling order, without the node itself), per A.6.
    /// </summary>
    public static string KeyFor(IReadOnlyList<Sibling> siblings, NodePosition position)
    {
        var index = position.Kind switch
        {
            PositionKind.First => 0,
            PositionKind.Last => siblings.Count,
            PositionKind.Before => IndexOf(siblings, position.SiblingId),
            PositionKind.After => IndexOf(siblings, position.SiblingId) + 1,
            _ => throw new ArgumentOutOfRangeException(nameof(position)),
        };

        var before = index > 0 ? siblings[index - 1].Sort : null;
        string? after = null;
        for (var i = index; i < siblings.Count; i++)
        {
            // Equal keys (possible after offline edits, A.6) have no key between them: use the
            // next larger key. Ties are ordered by NodeId, so the node lands after the equal ones.
            if (before is null || SortKey.Comparer.Compare(siblings[i].Sort, before) > 0)
            {
                after = siblings[i].Sort;
                break;
            }
        }

        return SortKey.Between(before, after);
    }

    private static int IndexOf(IReadOnlyList<Sibling> siblings, Guid nodeId)
    {
        for (var i = 0; i < siblings.Count; i++)
        {
            if (siblings[i].NodeId == nodeId)
            {
                return i;
            }
        }

        throw new DataException(DataErrorCode.NotFound, $"The node {nodeId} isn't a sibling here.");
    }
}
