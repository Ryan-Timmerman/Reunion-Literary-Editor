using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261214202939_Search : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<NpgsqlTsVector>(
            name: "SearchVector",
            table: "NodeRevisions",
            type: "tsvector",
            nullable: true);

        migrationBuilder.AddColumn<NpgsqlTsVector>(
            name: "SearchVector",
            table: "DocumentRevisions",
            type: "tsvector",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_SearchVector",
            table: "NodeRevisions",
            column: "SearchVector")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_SearchVector",
            table: "DocumentRevisions",
            column: "SearchVector")
            .Annotation("Npgsql:IndexMethod", "gin");

        // Fills the index for what exists already. This is the one place SQL reads content columns (A.13 rule 3): it is derived data,
        // written once, and no universe is encrypted yet. F-112 will have to build its own index in C#. Like the app from now on, it
        // indexes a node revision only if it changed the name or description (A.8), and caps a document's text (400,000 characters).
        // It runs as the database owner, so row-level security doesn't hide any rows from it.
        migrationBuilder.Sql("""
            UPDATE "DocumentRevisions" SET "SearchVector" = to_tsvector('english', left("PlainText", 400000));
            """);
        migrationBuilder.Sql("""
            UPDATE "NodeRevisions" AS r
            SET "SearchVector" = setweight(to_tsvector('english', x."Name"), 'A') || setweight(to_tsvector('english', x."Description"), 'B')
            FROM (
                SELECT "Id", "Name", "Description",
                    LAG("Name") OVER w AS "PreviousName", LAG("Description") OVER w AS "PreviousDescription"
                FROM "NodeRevisions" WINDOW w AS (PARTITION BY "NodeId" ORDER BY "ValidFrom")) AS x
            WHERE r."Id" = x."Id"
              AND (x."PreviousName" IS NULL OR x."PreviousName" <> x."Name" OR x."PreviousDescription" <> x."Description");
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_NodeRevisions_SearchVector",
            table: "NodeRevisions");

        migrationBuilder.DropIndex(
            name: "IX_DocumentRevisions_SearchVector",
            table: "DocumentRevisions");

        migrationBuilder.DropColumn(
            name: "SearchVector",
            table: "NodeRevisions");

        migrationBuilder.DropColumn(
            name: "SearchVector",
            table: "DocumentRevisions");
    }
}
