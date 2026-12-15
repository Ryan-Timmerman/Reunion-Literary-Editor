using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Statistics;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Daily word and node counts (F-81 for a universe, F-18.2 for one element). It reads the stored revisions once (IDs, parents, times and
/// word counts, never text) and <see cref="DailyCounts"/> replays them in C#, so a long history costs one pass instead of a snapshot per day.
/// Days are the viewer's local days, so the caller says which time zone. Viewers may read them, as they may read the history they come from.
/// </summary>
public sealed class DailyCountsService(DataServiceDependencies deps, UniverseService universes) : DataServiceBase(deps)
{
    /// <summary>The whole universe, a row per day with edits (F-81), up to <paramref name="at"/> (null for now).</summary>
    public async Task<DailyTable> GetUniverseAsync(Guid universeId, TimeZoneInfo zone, DateTime? at = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var history = await ReadAsync(universeId, at, ct).ConfigureAwait(false);
        return DailyCounts.Universe(history.Types, history.TypeOfNode, history.Nodes, history.Documents, zone);
    }

    /// <summary>One element: a column per child, each with the story words below it, a row per day with edits (F-18.2), up to <paramref name="at"/> (null for now).</summary>
    public async Task<DailyTable> GetElementAsync(Guid universeId, Guid nodeId, TimeZoneInfo zone, DateTime? at = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var history = await ReadAsync(universeId, at, ct).ConfigureAwait(false);
        if (!history.TypeOfNode.TryGetValue(nodeId, out var typeId) || history.Types.Any(t => t.Id == typeId && t.HasDocument))
        {
            throw NotFound("element", nodeId);
        }

        // Column titles are the children's latest names (a deleted child's last revision keeps its name).
        var children = history.Nodes.Where(c => c.ParentId == nodeId).Select(c => c.NodeId).Distinct().ToList();
        var names = new Dictionary<Guid, string>();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var latest = await IdChunks.LoadAsync(children, chunk => db.NodeRevisions.AsNoTracking()
            .Where(r => chunk.Contains(r.NodeId) && (at == null || r.ValidFrom <= at))
            .Select(r => new { r.NodeId, r.Name, r.ValidFrom }).ToListAsync(ct)).ConfigureAwait(false);
        foreach (var group in latest.GroupBy(r => r.NodeId))
        {
            names[group.Key] = Unprotect(universeId, group.OrderByDescending(r => r.ValidFrom).First().Name);
        }

        return DailyCounts.Element(nodeId, history.Types, history.TypeOfNode, names, history.Nodes, history.Documents, zone);
    }

    private async Task<History> ReadAsync(Guid universeId, DateTime? at, CancellationToken ct)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var structure = await universes.GetStructureRowsAsync(universeId, ct).ConfigureAwait(false);
        var types = structure.NodeTypes
            .Select(t => new StatisticsType(
                t.Id, t.Name, t.PluralName, t.HasDocument, t.ManuscriptRole, t.SystemKey == UniverseStructure.UniverseSystemKey, t.ColorHex))
            .ToList();

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var nodes = await db.NodeRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && (at == null || r.ValidFrom <= at))
            .Select(r => new NodeChange(r.ValidFrom, r.NodeId, r.ParentNodeId, r.IsDeleted)).ToListAsync(ct).ConfigureAwait(false);
        var documents = await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && (at == null || r.ValidFrom <= at))
            .Select(r => new DocumentChange(r.ValidFrom, r.NodeId, r.WordCount)).ToListAsync(ct).ConfigureAwait(false);
        var typeOfNode = await db.Nodes.AsNoTracking().Where(n => n.UniverseId == universeId)
            .Select(n => new { n.Id, n.NodeTypeId }).ToDictionaryAsync(n => n.Id, n => n.NodeTypeId, ct).ConfigureAwait(false);
        return new History(types, typeOfNode, nodes, documents);
    }

    private sealed record History(
        IReadOnlyList<StatisticsType> Types, IReadOnlyDictionary<Guid, Guid> TypeOfNode,
        IReadOnlyList<NodeChange> Nodes, IReadOnlyList<DocumentChange> Documents);
}
