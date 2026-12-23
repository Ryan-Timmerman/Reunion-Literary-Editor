using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReunionLiterary.Core.Search;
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

    protected override async Task LockDesignsAsync(Guid userId, CancellationToken ct)
    {
        var name = "reunion:designs:" + userId.ToString("N");
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct).ConfigureAwait(false);
    }

    protected override async Task EndDesignSharesAsync(Guid userId, CancellationToken ct) =>
        await Database.ExecuteSqlAsync($"SELECT reunion_end_design_shares({userId})", ct).ConfigureAwait(false);

    protected override async Task DeleteRemovedDesignsAsync(Guid userId, CancellationToken ct) =>
        await Database.ExecuteSqlAsync($"SELECT reunion_delete_removed_designs({userId})", ct).ConfigureAwait(false);

    /// <summary>Reads through the <c>reunion_redeem_design_code</c> function, which refuses signed-out and guest callers (A.11).</summary>
    protected override async Task<Services.SharedDesign?> FindSharedDesignAsync(string hash, DateTime now, CancellationToken ct) =>
        (await Database.SqlQuery<Services.SharedDesign>($"""
            SELECT out_name AS "Name", out_description AS "Description", out_definition AS "Definition"
            FROM reunion_redeem_design_code({hash}, {now})
            """).ToListAsync(ct).ConfigureAwait(false)).SingleOrDefault();

    /// <summary>Counts in the <c>reunion_structure_usage</c> function, which checks for itself that the caller administers the server (A.11).</summary>
    protected override async Task<StructureUsage> ReadStructureUsageAsync(Guid universeId, CancellationToken ct)
    {
        var rows = await Database.SqlQuery<UsageRow>($"SELECT out_kind AS \"Kind\", out_id AS \"Id\", out_count AS \"Count\" FROM reunion_structure_usage({universeId})")
            .ToListAsync(ct).ConfigureAwait(false);
        Dictionary<Guid, int> Of(string kind) => rows.Where(r => r.Kind == kind).ToDictionary(r => r.Id, r => r.Count);
        return new StructureUsage(Of("nodes"), Of("liveNodes"), Of("topLevel"), Of("links"), Of("liveLinks"));
    }

    private sealed class UsageRow
    {
        public string Kind { get; set; } = "";
        public Guid Id { get; set; }
        public int Count { get; set; }
    }

    /// <summary>Deletes a universe in the <c>reunion_delete_universe</c> function, which checks for itself that the caller administers the server (A.11).</summary>
    protected override async Task<bool> TryDeleteUniverseRowsAsync(
        Guid universeId, string filterKey, string viewKey, string selectionPrefix, string lastUniverseKey, CancellationToken ct)
    {
        await Database.ExecuteSqlAsync(
            $"SELECT reunion_delete_universe({universeId}, {filterKey}, {viewKey}, {selectionPrefix}, {lastUniverseKey})", ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>Purges agent revisions in the <c>reunion_purge_agent_revisions</c> function, which checks the caller owns the universe (W-14.7).</summary>
    protected override async Task<AgentPurgeCounts> PurgeAgentRevisionsAsync(Guid universeId, DateTime since, CancellationToken ct) =>
        (await Database.SqlQuery<AgentPurgeCounts>($"""
            SELECT out_node_revisions AS "NodeRevisions", out_document_revisions AS "DocumentRevisions", out_nodes AS "Nodes", out_skipped AS "Skipped",
                   out_links AS "Links", out_labels AS "Labels"
            FROM reunion_purge_agent_revisions({universeId}, {since})
            """).ToListAsync(ct).ConfigureAwait(false)).Single();

    // The search index (A.8): a tsvector column on each revision row, filled by the app in the same transaction (not a GENERATED column,
    // so an encrypted universe can leave it NULL, A.13). The app hands over text it has already put through SearchText (words and stems,
    // lower case, no accents), so the 'simple' configuration only has to split on spaces: no stop words, no URL or path parsing, no
    // dictionary of its own. Names weigh A, descriptions B.
    protected override async Task IndexDocumentsAsync(IReadOnlyList<DocumentIndexRow> rows, CancellationToken ct)
    {
        var result = await GuardedAsync(rows, async batch =>
        {
            var ids = batch.Select(r => r.RevisionId).ToArray();
            var bodies = batch.Select(r => r.PlainText).ToArray();
            return await Database.ExecuteSqlAsync($"""
                UPDATE "DocumentRevisions" AS r SET "SearchVector" = to_tsvector('simple', t.body)
                FROM unnest({ids}, {bodies}) AS t(id, body) WHERE r."Id" = t.id
                """, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
        EnsureAllIndexed(result, rows.Count);
    }

    protected override async Task IndexNodesAsync(IReadOnlyList<NodeIndexRow> rows, CancellationToken ct)
    {
        var result = await GuardedAsync(rows, async batch =>
        {
            var ids = batch.Select(r => r.RevisionId).ToArray();
            var names = batch.Select(r => r.Name).ToArray();
            var descriptions = batch.Select(r => r.Description).ToArray();
            return await Database.ExecuteSqlAsync($"""
                UPDATE "NodeRevisions" AS r
                SET "SearchVector" = setweight(to_tsvector('simple', t.name), 'A') || setweight(to_tsvector('simple', t.description), 'B')
                FROM unnest({ids}, {names}, {descriptions}) AS t(id, name, description) WHERE r."Id" = t.id
                """, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
        EnsureAllIndexed(result, rows.Count);
    }

    /// <summary>
    /// Runs an index update in a savepoint. A row PostgreSQL refuses to index (a <c>tsvector</c> past 1 MB, SQLSTATE 54000) must not
    /// make the user's save fail, so on that error the rows are tried one by one and the ones it refuses are left without a search row.
    /// <see cref="SearchText.MaxIndexBytes"/> keeps a row far below the limit, so this is a guard, not a path anyone should take.
    /// </summary>
    private async Task<IndexResult> GuardedAsync<T>(IReadOnlyList<T> rows, Func<IReadOnlyList<T>, Task<int>> update, CancellationToken ct)
    {
        var transaction = Database.CurrentTransaction ?? throw new InvalidOperationException("The search index is written inside the save's transaction.");
        await transaction.CreateSavepointAsync("search_index", ct).ConfigureAwait(false);
        try
        {
            var updated = await update(rows).ConfigureAwait(false);
            await transaction.ReleaseSavepointAsync("search_index", ct).ConfigureAwait(false);
            return new IndexResult(updated, 0);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ProgramLimitExceeded)
        {
            await transaction.RollbackToSavepointAsync("search_index", ct).ConfigureAwait(false);
            await transaction.ReleaseSavepointAsync("search_index", ct).ConfigureAwait(false);
            if (rows.Count == 1)
            {
                return new IndexResult(0, 1);
            }

            var total = new IndexResult(0, 0);
            foreach (var row in rows)
            {
                var one = await GuardedAsync([row], update, ct).ConfigureAwait(false);
                total = new IndexResult(total.Updated + one.Updated, total.Skipped + one.Skipped);
            }

            return total;
        }
    }

    private readonly record struct IndexResult(int Updated, int Skipped);

    // Row-level security hides a row the user may not update by changing nothing, with no error. An index that silently misses rows
    // would be a search that silently misses documents, so a short count is a bug to surface, not to ignore.
    private static void EnsureAllIndexed(IndexResult result, int expected)
    {
        if (result.Updated + result.Skipped != expected)
        {
            throw new InvalidOperationException(
                $"The search index was updated for {result.Updated} of {expected} revisions; the others weren't visible to this user.");
        }
    }

    protected override Task ClearSearchIndexAsync(Guid universeId, CancellationToken ct) =>
        Database.ExecuteSqlAsync($"""
            UPDATE "DocumentRevisions" SET "SearchVector" = NULL WHERE "UniverseId" = {universeId} AND "SearchVector" IS NOT NULL;
            UPDATE "NodeRevisions" SET "SearchVector" = NULL WHERE "UniverseId" = {universeId} AND "SearchVector" IS NOT NULL;
            """, ct);

    protected override async Task<List<Guid>> FindDocumentRevisionsAsync(
        Guid universeId, Core.Search.SearchTerms terms, bool currentOnly, int limit, int offset, CancellationToken ct)
    {
        var query = terms.ToTsQuery();
        return currentOnly
            ? await Database.SqlQuery<Guid>($"""
                SELECT r."Id" AS "Value" FROM "DocumentRevisions" r
                WHERE r."UniverseId" = {universeId} AND r."ValidTo" IS NULL AND r."SearchVector" @@ to_tsquery('simple', {query})
                ORDER BY ts_rank_cd(r."SearchVector", to_tsquery('simple', {query})) DESC, r."Id" LIMIT {limit} OFFSET {offset}
                """).ToListAsync(ct).ConfigureAwait(false)
            : await Database.SqlQuery<Guid>($"""
                SELECT r."Id" AS "Value" FROM "DocumentRevisions" r
                WHERE r."UniverseId" = {universeId} AND r."SearchVector" @@ to_tsquery('simple', {query})
                ORDER BY ts_rank_cd(r."SearchVector", to_tsquery('simple', {query})) DESC, r."Id" LIMIT {limit} OFFSET {offset}
                """).ToListAsync(ct).ConfigureAwait(false);
    }

    protected override async Task<List<Guid>> FindNodeRevisionsAsync(Guid universeId, Core.Search.SearchTerms terms, int limit, int offset, CancellationToken ct)
    {
        var query = terms.ToTsQuery();
        return await Database.SqlQuery<Guid>($"""
            SELECT r."Id" AS "Value" FROM "NodeRevisions" r
            WHERE r."UniverseId" = {universeId} AND r."SearchVector" @@ to_tsquery('simple', {query})
            ORDER BY ts_rank_cd(r."SearchVector", to_tsquery('simple', {query})) DESC, r."Id" LIMIT {limit} OFFSET {offset}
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
