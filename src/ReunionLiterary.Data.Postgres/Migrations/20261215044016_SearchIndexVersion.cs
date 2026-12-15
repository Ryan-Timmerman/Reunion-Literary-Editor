using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261215044016_SearchIndexVersion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "SearchIndexVersion",
            table: "Universes",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        // The vectors written so far were made with the 'english' configuration and no text pipeline. They stay until the start-up pass
        // rewrites them for every universe whose SearchIndexVersion is below the current one (all of them, now): it needs C#, not SQL.
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "SearchIndexVersion",
            table: "Universes");
    }
}
