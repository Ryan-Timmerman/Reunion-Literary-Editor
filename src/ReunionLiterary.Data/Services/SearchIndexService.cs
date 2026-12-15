using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Search;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Rebuilds a universe's search index from its stored text (A.8). The index text is made in C# by <see cref="SearchText"/>, so when that
/// pipeline changes (<see cref="SearchText.IndexVersion"/>) the rows written by the old one are wrong, and SQL can't fix them. Start-up
/// runs <see cref="RebuildStaleAsync"/>, which rewrites the index of every universe below the current version. It reads the text
/// through <c>IContentProtector</c> like everything else, and it is also the "rebuild the index" tool a restored database needs.
/// </summary>
public sealed class SearchIndexService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>How many revisions (or nodes) are read and indexed at a time.</summary>
    private const int BatchSize = 200;

    /// <summary>Rebuilds every universe whose index was written by an older version of the text pipeline.</summary>
    /// <returns>How many universes were rebuilt.</returns>
    public async Task<int> RebuildStaleAsync(CancellationToken ct = default)
    {
        List<Guid> stale;
        await using (var db = await OpenSystemAsync(ct).ConfigureAwait(false))
        {
            db.RunAsSchemaOwner = true; // every universe, whoever may read it (A.11)
            stale = await db.Universes.AsNoTracking().Where(u => u.SearchIndexVersion < SearchText.IndexVersion).Select(u => u.Id).ToListAsync(ct).ConfigureAwait(false);
        }

        var rebuilt = 0;
        foreach (var universeId in stale)
        {
            if (await RebuildAsync(universeId, ct).ConfigureAwait(false))
            {
                rebuilt++;
            }
        }

        return rebuilt;
    }

    /// <summary>
    /// Writes a universe's index again from scratch, in one transaction under the universe's write lock. A universe that doesn't allow search
    /// (A.13 rule 9) ends up with no rows, as a save would leave it.
    /// </summary>
    /// <returns>False if another process had already rebuilt it.</returns>
    public async Task<bool> RebuildAsync(Guid universeId, CancellationToken ct = default)
    {
        var allowed = (await Deps.Capabilities.CheckAsync(universeId, UniverseCapability.FullTextSearch, ct).ConfigureAwait(false)).IsAllowed;
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        db.RunAsSchemaOwner = true;
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        var version = await db.Universes.AsNoTracking().Where(u => u.Id == universeId).Select(u => (int?)u.SearchIndexVersion).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (version is null || version >= SearchText.IndexVersion)
        {
            return false;
        }

        await db.ClearSearchIndexAsync(universeId, ct).ConfigureAwait(false);
        if (allowed)
        {
            await IndexDocumentsAsync(db, universeId, ct).ConfigureAwait(false);
            await IndexNamesAsync(db, universeId, ct).ConfigureAwait(false);
        }

        await db.Universes.Where(u => u.Id == universeId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.SearchIndexVersion, SearchText.IndexVersion), ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Every document revision is indexed, because each save is a text change.</summary>
    private async Task IndexDocumentsAsync(ReunionDbContext db, Guid universeId, CancellationToken ct)
    {
        var ids = await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId).Select(r => r.Id).ToListAsync(ct).ConfigureAwait(false);
        foreach (var batch in ids.Chunk(BatchSize))
        {
            var texts = await db.DocumentRevisions.AsNoTracking().Where(r => batch.Contains(r.Id))
                .Select(r => new { r.Id, r.NodeId, r.PlainText }).ToListAsync(ct).ConfigureAwait(false);
            var rows = texts.Select(r => new DocumentIndexRow(r.Id, r.NodeId, universeId, SearchText.IndexText(Unprotect(universeId, r.PlainText)))).ToList();
            await db.IndexDocumentsAsync(rows, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Only a revision that changed the name or description is indexed (A.8): a move, a delete or a tag edit repeats the text.</summary>
    private async Task IndexNamesAsync(ReunionDbContext db, Guid universeId, CancellationToken ct)
    {
        var nodeIds = await db.NodeRevisions.AsNoTracking().Where(r => r.UniverseId == universeId).Select(r => r.NodeId).Distinct().ToListAsync(ct).ConfigureAwait(false);
        foreach (var batch in nodeIds.Chunk(BatchSize))
        {
            var revisions = await db.NodeRevisions.AsNoTracking().Where(r => batch.Contains(r.NodeId))
                .Select(r => new { r.Id, r.NodeId, r.ValidFrom, r.Name, r.Description }).ToListAsync(ct).ConfigureAwait(false);
            var rows = new List<NodeIndexRow>();
            foreach (var chain in revisions.GroupBy(r => r.NodeId))
            {
                string? previousName = null;
                string? previousDescription = null;
                foreach (var revision in chain.OrderBy(r => r.ValidFrom))
                {
                    var name = Unprotect(universeId, revision.Name);
                    var description = Unprotect(universeId, revision.Description);
                    if (name != previousName || description != previousDescription)
                    {
                        rows.Add(new NodeIndexRow(revision.Id, revision.NodeId, universeId, SearchText.IndexText(name), SearchText.IndexText(description)));
                    }

                    previousName = name;
                    previousDescription = description;
                }
            }

            if (rows.Count > 0)
            {
                await db.IndexNodesAsync(rows, ct).ConfigureAwait(false);
            }
        }
    }
}
