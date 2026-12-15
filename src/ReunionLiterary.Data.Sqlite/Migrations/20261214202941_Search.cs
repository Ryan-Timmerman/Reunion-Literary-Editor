using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Sqlite.Migrations;

/// <summary>
/// The full-text search index (A.8): two FTS5 tables. They are not in the EF model (EF can't map virtual tables), so this migration is
/// written by hand, and the model snapshot has nothing for them.
/// </summary>
/// <inheritdoc />
public partial class _20261214202941_Search : Migration
{
    // Porter stemming over unicode61 matches TRWEdit3's English search; remove_diacritics 2 lets "cafe" find "café". The ID columns are
    // UNINDEXED: stored with the row, but never searched.
    private const string Tokenizer = "tokenize = 'porter unicode61 remove_diacritics 2'";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql($"""
            CREATE VIRTUAL TABLE "SearchDocuments" USING fts5(
                "Body", "RevisionId" UNINDEXED, "NodeId" UNINDEXED, "UniverseId" UNINDEXED, {Tokenizer});
            """);
        migrationBuilder.Sql($"""
            CREATE VIRTUAL TABLE "SearchNames" USING fts5(
                "Name", "Description", "RevisionId" UNINDEXED, "NodeId" UNINDEXED, "UniverseId" UNINDEXED, {Tokenizer});
            """);

        // Fills the index for what exists already. This is the one place SQL reads content columns (A.13 rule 3): it is derived data,
        // written once, and no universe is encrypted yet. F-112 will have to build its own index in C#. Like the app from now on, it
        // indexes a node revision only if it changed the name or description (A.8), and caps a document's text (400,000 characters).
        migrationBuilder.Sql("""
            INSERT INTO "SearchDocuments" ("Body", "RevisionId", "NodeId", "UniverseId")
            SELECT substr("PlainText", 1, 400000), "Id", "NodeId", "UniverseId" FROM "DocumentRevisions";
            """);
        migrationBuilder.Sql("""
            INSERT INTO "SearchNames" ("Name", "Description", "RevisionId", "NodeId", "UniverseId")
            SELECT "Name", "Description", "Id", "NodeId", "UniverseId" FROM (
                SELECT "Name", "Description", "Id", "NodeId", "UniverseId",
                    LAG("Name") OVER w AS "PreviousName", LAG("Description") OVER w AS "PreviousDescription"
                FROM "NodeRevisions" WINDOW w AS (PARTITION BY "NodeId" ORDER BY "ValidFrom"))
            WHERE "PreviousName" IS NULL OR "PreviousName" <> "Name" OR "PreviousDescription" <> "Description";
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""DROP TABLE "SearchNames";""");
        migrationBuilder.Sql("""DROP TABLE "SearchDocuments";""");
    }
}
