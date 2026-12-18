using System.Data;
using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Makes the empty SQLite database a universe download is written into (A.10). The SQLite provider implements it, so this project
/// stays free of providers.
/// </summary>
public interface IUniverseFileFactory
{
    /// <summary>A context on a new database file at <paramref name="path"/>, not yet migrated. Disposing it closes the file.</summary>
    ReunionDbContext Create(string path);
}

/// <summary>
/// Universe download (W-08, W-13.1, A.10): one universe, with its whole history and configuration, as a SQLite file the local app
/// opens. Drafts, preferences, templates and everything about access are left out. The search index isn't copied: the app that
/// opens the file builds it (<see cref="SearchIndexService"/>).
/// </summary>
public sealed class UniverseFileService(DataServiceDependencies deps, IUniverseFileFactory files) : DataServiceBase(deps)
{
    /// <summary>How many rows are held before they are written.</summary>
    private const int BatchSize = 500;

    /// <summary>
    /// The file's bytes. Needs <see cref="UniverseRole.Manager"/>, because it holds the whole history (W-03.9), and a universe that
    /// allows <see cref="UniverseCapability.Download"/>, or <see cref="DataErrorCode.Invalid"/>.
    /// </summary>
    public async Task<byte[]> CreateAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        var capability = await Deps.Capabilities.CheckAsync(universeId, UniverseCapability.Download, ct).ConfigureAwait(false);
        if (!capability.IsAllowed)
        {
            throw new DataException(DataErrorCode.Invalid, capability.Reason ?? "This universe can't be downloaded.");
        }

        var folder = Directory.CreateTempSubdirectory("reunion-download-");
        try
        {
            var path = Path.Combine(folder.FullName, "universe.db");
            await using (var target = files.Create(path))
            {
                await target.Database.MigrateAsync(ct).ConfigureAwait(false);
                await CopyAsync(universeId, target, ct).ConfigureAwait(false);
            }

            return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        }
        finally
        {
            // It holds the universe's content: don't leave it behind.
            folder.Delete(recursive: true);
        }
    }

    private async Task CopyAsync(Guid universeId, ReunionDbContext target, CancellationToken ct)
    {
        await using var source = await OpenAsync(ct).ConfigureAwait(false);

        // One snapshot of the source, so the file is consistent while others go on writing (PostgreSQL's default isn't one).
        await using var reading = await source.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct).ConfigureAwait(false);
        await using var writing = await target.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        var universe = await source.Universes.AsNoTracking().SingleOrDefaultAsync(u => u.Id == universeId, ct).ConfigureAwait(false)
            ?? throw NotFound("universe", universeId);

        await CopyUsersAsync(source, target, universe, ct).ConfigureAwait(false);

        universe.SearchIndexVersion = 0; // no index in the file yet: the app that opens it builds one
        await WriteAsync(target, [universe], ct).ConfigureAwait(false);

        // In the order the foreign keys need.
        await CopyRowsAsync(target, source.ReferenceTypes.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.UniverseViews.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.NodeTypes.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.NodeTypeChildRules.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.ReferenceTypeRules.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.Nodes.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.NodeRevisions.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.DocumentRevisions.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.DocumentVersionTags.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.NodeReferences.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.UniverseSettings.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);
        await CopyRowsAsync(target, source.TagPalette.Where(r => r.UniverseId == universeId), ct).ConfigureAwait(false);

        await writing.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The users the universe's rows name, and whoever is downloading it. The local app signs in as the oldest user of a database
    /// (it has no accounts), so the downloader is made the oldest: what they then write offline is theirs.
    /// </summary>
    private async Task CopyUsersAsync(ReunionDbContext source, ReunionDbContext target, Universe universe, CancellationToken ct)
    {
        var id = universe.Id;
        var ids = new HashSet<Guid> { UserId, universe.OwnerUserId, universe.CreatedBy };
        if (universe.ArchivedBy is { } archiver)
        {
            ids.Add(archiver);
        }

        ids.UnionWith(await source.Nodes.Where(r => r.UniverseId == id).Select(r => r.CreatedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));
        ids.UnionWith(await source.NodeRevisions.Where(r => r.UniverseId == id).Select(r => r.EditedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));
        ids.UnionWith(await source.DocumentRevisions.Where(r => r.UniverseId == id).Select(r => r.EditedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));
        ids.UnionWith(await source.DocumentVersionTags.Where(r => r.UniverseId == id).Select(r => r.EditedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));
        ids.UnionWith(await source.NodeReferences.Where(r => r.UniverseId == id).Select(r => r.CreatedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));
        ids.UnionWith((await source.NodeReferences.Where(r => r.UniverseId == id && r.EndedBy != null).Select(r => r.EndedBy).Distinct()
            .ToListAsync(ct).ConfigureAwait(false)).OfType<Guid>());
        ids.UnionWith(await source.UniverseSettings.Where(r => r.UniverseId == id).Select(r => r.EditedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));
        ids.UnionWith(await source.TagPalette.Where(r => r.UniverseId == id).Select(r => r.EditedBy).Distinct().ToListAsync(ct).ConfigureAwait(false));

        foreach (var batch in ids.Chunk(BatchSize))
        {
            var users = await source.Users.AsNoTracking().Where(u => batch.Contains(u.Id)).Select(u => new { u.Id, u.DisplayName })
                .ToListAsync(ct).ConfigureAwait(false);
            await WriteAsync(target, users.Select(u => new User
            {
                Id = u.Id,
                DisplayName = u.DisplayName,
                CreatedAt = u.Id == UserId ? universe.CreatedAt.AddTicks(-TimeSpan.TicksPerMicrosecond) : universe.CreatedAt,
            }), ct).ConfigureAwait(false);
        }
    }

    private static async Task CopyRowsAsync<T>(ReunionDbContext target, IQueryable<T> rows, CancellationToken ct)
        where T : class
    {
        var batch = new List<T>(BatchSize);
        await foreach (var row in rows.AsNoTracking().AsAsyncEnumerable().WithCancellation(ct).ConfigureAwait(false))
        {
            batch.Add(row);
            if (batch.Count == BatchSize)
            {
                await WriteAsync(target, batch, ct).ConfigureAwait(false);
                batch.Clear();
            }
        }

        await WriteAsync(target, batch, ct).ConfigureAwait(false);
    }

    private static async Task WriteAsync<T>(ReunionDbContext target, IEnumerable<T> rows, CancellationToken ct)
        where T : class
    {
        target.Set<T>().AddRange(rows);
        await target.SaveChangesAsync(ct).ConfigureAwait(false);
        target.ChangeTracker.Clear(); // a large universe mustn't be held in memory twice
    }
}
