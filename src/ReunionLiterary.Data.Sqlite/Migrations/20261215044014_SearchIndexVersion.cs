using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261215044014_SearchIndexVersion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "SearchIndexVersion",
            table: "Universes",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        // The index text is now made by SearchText (words and stems, no accents), so SQLite's own stemming and diacritics handling go: plain
        // unicode61 splits what is already words. The tables are recreated empty; the start-up pass fills them for every universe whose
        // SearchIndexVersion is below the current one (all of them, now). They aren't in the EF model, as in the Search migration.
        migrationBuilder.Sql("""DROP TABLE "SearchDocuments";""");
        migrationBuilder.Sql("""DROP TABLE "SearchNames";""");
        migrationBuilder.Sql("""
            CREATE VIRTUAL TABLE "SearchDocuments" USING fts5(
                "Body", "RevisionId" UNINDEXED, "NodeId" UNINDEXED, "UniverseId" UNINDEXED, tokenize = 'unicode61');
            """);
        migrationBuilder.Sql("""
            CREATE VIRTUAL TABLE "SearchNames" USING fts5(
                "Name", "Description", "RevisionId" UNINDEXED, "NodeId" UNINDEXED, "UniverseId" UNINDEXED, tokenize = 'unicode61');
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // The tables stay as they are: porter stemming only changes how they match, and the older text can't be rebuilt in SQL.
        migrationBuilder.DropColumn(
            name: "SearchIndexVersion",
            table: "Universes");
    }
}
