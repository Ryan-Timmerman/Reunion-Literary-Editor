using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ReunionLiterary.Core.Time;

namespace ReunionLiterary.Data.Sqlite;

/// <summary>The local apps' database (R-14). Owns the SQLite migrations.</summary>
public class SqliteReunionDbContext(DbContextOptions<SqliteReunionDbContext> options) : ReunionDbContext(options)
{
    protected override object ToDbTimestamp(DateTime utc) => UtcTextConverter.Format(utc);

    // SQLITE_CONSTRAINT_UNIQUE (2067). The primary key variant (1555) is left out on purpose.
    protected override bool IsUniqueViolation(DbUpdateException exception) =>
        exception?.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 };

    // The search index is two FTS5 tables the Search migration creates (A.8). They aren't in the EF model: only raw SQL uses them.
    // Both are written by the app, so an encrypted universe simply has no rows in them (A.13). Ids are UNINDEXED: stored, never searched.
    protected override async Task IndexDocumentsAsync(IReadOnlyList<DocumentIndexRow> rows, CancellationToken ct)
    {
        foreach (var row in rows)
        {
            await Database.ExecuteSqlAsync(
                $"INSERT INTO \"SearchDocuments\" (\"Body\", \"RevisionId\", \"NodeId\", \"UniverseId\") VALUES ({row.PlainText}, {row.RevisionId}, {row.NodeId}, {row.UniverseId})", ct)
                .ConfigureAwait(false);
        }
    }

    protected override async Task IndexNodesAsync(IReadOnlyList<NodeIndexRow> rows, CancellationToken ct)
    {
        foreach (var row in rows)
        {
            await Database.ExecuteSqlAsync(
                $"INSERT INTO \"SearchNames\" (\"Name\", \"Description\", \"RevisionId\", \"NodeId\", \"UniverseId\") VALUES ({row.Name}, {row.Description}, {row.RevisionId}, {row.NodeId}, {row.UniverseId})", ct)
                .ConfigureAwait(false);
        }
    }

    protected override async Task<List<Guid>> FindDocumentRevisionsAsync(
        Guid universeId, Core.Search.SearchTerms terms, bool currentOnly, int limit, int offset, CancellationToken ct)
    {
        var query = terms.ToFts5Query();

        // The join only narrows to current revisions by their validity (not content), so the limit counts useful matches.
        return currentOnly
            ? await Database.SqlQuery<Guid>($"""
                SELECT "SearchDocuments"."RevisionId" AS "Value" FROM "SearchDocuments"
                JOIN "DocumentRevisions" ON "DocumentRevisions"."Id" = "SearchDocuments"."RevisionId"
                WHERE "SearchDocuments" MATCH {query} AND "SearchDocuments"."UniverseId" = {universeId} AND "DocumentRevisions"."ValidTo" IS NULL
                ORDER BY bm25("SearchDocuments"), "SearchDocuments"."RevisionId" LIMIT {limit} OFFSET {offset}
                """).ToListAsync(ct).ConfigureAwait(false)
            : await Database.SqlQuery<Guid>($"""
                SELECT "RevisionId" AS "Value" FROM "SearchDocuments"
                WHERE "SearchDocuments" MATCH {query} AND "UniverseId" = {universeId}
                ORDER BY bm25("SearchDocuments"), "RevisionId" LIMIT {limit} OFFSET {offset}
                """).ToListAsync(ct).ConfigureAwait(false);
    }

    protected override async Task<List<Guid>> FindNodeRevisionsAsync(Guid universeId, Core.Search.SearchTerms terms, int limit, int offset, CancellationToken ct)
    {
        var query = terms.ToFts5Query();

        // bm25 weights the columns in order: a word in the name counts ten times as much as one in the description (A.8: weights A and B).
        return await Database.SqlQuery<Guid>($"""
            SELECT "RevisionId" AS "Value" FROM "SearchNames"
            WHERE "SearchNames" MATCH {query} AND "UniverseId" = {universeId}
            ORDER BY bm25("SearchNames", 10.0, 1.0), "RevisionId" LIMIT {limit} OFFSET {offset}
            """).ToListAsync(ct).ConfigureAwait(false);
    }

    protected override Task ClearSearchIndexAsync(Guid universeId, CancellationToken ct) => DeleteSearchRowsAsync(universeId, ct);

    protected override async Task DeleteSearchRowsAsync(Guid universeId, CancellationToken ct)
    {
        await Database.ExecuteSqlAsync($"DELETE FROM \"SearchDocuments\" WHERE \"UniverseId\" = {universeId}", ct).ConfigureAwait(false);
        await Database.ExecuteSqlAsync($"DELETE FROM \"SearchNames\" WHERE \"UniverseId\" = {universeId}", ct).ConfigureAwait(false);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);

        // SQLite has no timestamp type ("Timestamps (UTC)"): store fixed-width UTC text.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcTextConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcTextConverter>();
    }
}

/// <summary>
/// Stores a UTC timestamp as fixed-width ISO-8601 text with microseconds, e.g.
/// <c>2026-12-13T09:30:00.123456Z</c>, so text order equals time order, and reads it back with
/// <see cref="DateTimeKind.Utc"/>. Writing a non-UTC value throws, as Npgsql does on PostgreSQL.
/// </summary>
public sealed class UtcTextConverter() : ValueConverter<DateTime, string>(v => Format(v), v => Parse(v))
{
    private const string Pattern = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffff'Z'";

    public static string Format(DateTime utc) => UtcTime.Truncate(utc).ToString(Pattern, CultureInfo.InvariantCulture);

    public static DateTime Parse(string text) =>
        DateTime.ParseExact(text, Pattern, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
