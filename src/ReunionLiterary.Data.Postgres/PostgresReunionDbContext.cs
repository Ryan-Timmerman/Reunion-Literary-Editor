using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Postgres;

/// <summary>The server's database (R-14). Owns the PostgreSQL migrations.</summary>
/// <remarks>Timestamps map to <c>timestamptz</c>; Npgsql only accepts UTC values for it, which enforces the UTC rule.</remarks>
public class PostgresReunionDbContext(DbContextOptions<PostgresReunionDbContext> options) : ReunionDbContext(options)
{
    // Primary keys are named PK_<table> by EF; a collision there is a bug, not a conflict.
    protected override bool IsUniqueViolation(DbUpdateException exception) =>
        exception?.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && pg.ConstraintName?.StartsWith("PK_", StringComparison.Ordinal) != true;

    /// <summary>
    /// A transaction-scoped advisory lock keyed on the universe (A.1 "Concurrent writes"). The key is
    /// the UUID's last 8 bytes, which are random in a UUIDv7; two universes sharing a key would only
    /// wait for each other.
    /// </summary>
    protected override async Task LockUniverseAsync(Guid universeId, CancellationToken ct)
    {
        var key = BitConverter.ToInt64(universeId.ToByteArray(), 8);
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", ct).ConfigureAwait(false);
    }

    /// <summary>The audience lock (see <see cref="ReunionDbContext.LockAudienceAsync"/>): a different key space from universe locks.</summary>
    protected override async Task LockAudienceAsync(Guid? audienceId, CancellationToken ct)
    {
        var name = audienceId is { } id ? "reunion:group:" + id.ToString("N") : "reunion:everyone";
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct).ConfigureAwait(false);
    }

    /// <summary>Deletes a universe in the <c>reunion_delete_universe</c> function, which checks for itself that the caller administers the server (A.11).</summary>
    protected override async Task<bool> TryDeleteUniverseRowsAsync(
        Guid universeId, string filterKey, string viewKey, string selectionPrefix, string lastUniverseKey, CancellationToken ct)
    {
        await Database.ExecuteSqlAsync(
            $"SELECT reunion_delete_universe({universeId}, {filterKey}, {viewKey}, {selectionPrefix}, {lastUniverseKey})", ct).ConfigureAwait(false);
        return true;
    }

    // The search index (A.8): a tsvector column on each revision row, filled by the app in the same transaction (not a GENERATED column,
    // so an encrypted universe can leave it NULL, A.13). English with stemming, matching TRWEdit3; names weigh A, descriptions B.
    protected override async Task IndexDocumentsAsync(IReadOnlyList<DocumentIndexRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.RevisionId).ToArray();
        var bodies = rows.Select(r => r.PlainText).ToArray();
        var updated = await Database.ExecuteSqlAsync($"""
            UPDATE "DocumentRevisions" AS r SET "SearchVector" = to_tsvector('english', t.body)
            FROM unnest({ids}, {bodies}) AS t(id, body) WHERE r."Id" = t.id
            """, ct).ConfigureAwait(false);
        EnsureAllIndexed(updated, rows.Count);
    }

    protected override async Task IndexNodesAsync(IReadOnlyList<NodeIndexRow> rows, CancellationToken ct)
    {
        var ids = rows.Select(r => r.RevisionId).ToArray();
        var names = rows.Select(r => r.Name).ToArray();
        var descriptions = rows.Select(r => r.Description).ToArray();
        var updated = await Database.ExecuteSqlAsync($"""
            UPDATE "NodeRevisions" AS r
            SET "SearchVector" = setweight(to_tsvector('english', t.name), 'A') || setweight(to_tsvector('english', t.description), 'B')
            FROM unnest({ids}, {names}, {descriptions}) AS t(id, name, description) WHERE r."Id" = t.id
            """, ct).ConfigureAwait(false);
        EnsureAllIndexed(updated, rows.Count);
    }

    // Row-level security hides a row the user may not update by changing nothing, with no error. An index that silently misses rows
    // would be a search that silently misses documents, so a short count is a bug to surface, not to ignore.
    private static void EnsureAllIndexed(int updated, int expected)
    {
        if (updated != expected)
        {
            throw new InvalidOperationException($"The search index was updated for {updated} of {expected} revisions; the others weren't visible to this user.");
        }
    }

    protected override async Task<List<Guid>> FindDocumentRevisionsAsync(
        Guid universeId, Core.Search.SearchTerms terms, bool currentOnly, int limit, CancellationToken ct)
    {
        var query = terms.ToTsQuery();
        return currentOnly
            ? await Database.SqlQuery<Guid>($"""
                SELECT r."Id" AS "Value" FROM "DocumentRevisions" r
                WHERE r."UniverseId" = {universeId} AND r."ValidTo" IS NULL AND r."SearchVector" @@ to_tsquery('english', {query})
                ORDER BY ts_rank_cd(r."SearchVector", to_tsquery('english', {query})) DESC, r."Id" LIMIT {limit}
                """).ToListAsync(ct).ConfigureAwait(false)
            : await Database.SqlQuery<Guid>($"""
                SELECT r."Id" AS "Value" FROM "DocumentRevisions" r
                WHERE r."UniverseId" = {universeId} AND r."SearchVector" @@ to_tsquery('english', {query})
                ORDER BY ts_rank_cd(r."SearchVector", to_tsquery('english', {query})) DESC, r."Id" LIMIT {limit}
                """).ToListAsync(ct).ConfigureAwait(false);
    }

    protected override async Task<List<Guid>> FindNodeRevisionsAsync(Guid universeId, Core.Search.SearchTerms terms, int limit, CancellationToken ct)
    {
        var query = terms.ToTsQuery();
        return await Database.SqlQuery<Guid>($"""
            SELECT r."Id" AS "Value" FROM "NodeRevisions" r
            WHERE r."UniverseId" = {universeId} AND r."SearchVector" @@ to_tsquery('english', {query})
            ORDER BY ts_rank_cd(r."SearchVector", to_tsquery('english', {query})) DESC, r."Id" LIMIT {limit}
            """).ToListAsync(ct).ConfigureAwait(false);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Shadow properties: the search vectors are the database's business, not the entities' (A.8).
        modelBuilder.Entity<DocumentRevision>(e =>
        {
            e.Property<NpgsqlTypes.NpgsqlTsVector?>("SearchVector");
            e.HasIndex("SearchVector").HasMethod("gin").HasDatabaseName("IX_DocumentRevisions_SearchVector");
        });
        modelBuilder.Entity<NodeRevision>(e =>
        {
            e.Property<NpgsqlTypes.NpgsqlTsVector?>("SearchVector");
            e.HasIndex("SearchVector").HasMethod("gin").HasDatabaseName("IX_NodeRevisions_SearchVector");
        });

        // Accounts, groups and sharing exist only on the server (A.2 "Access control", A.10).
        AccessModel.Configure(modelBuilder);

        // Sort keys compare byte by byte (A.6); PostgreSQL's default collation is language-aware.
        modelBuilder.Entity<NodeRevision>().Property(x => x.Sort).UseCollation("C");
    }
}
