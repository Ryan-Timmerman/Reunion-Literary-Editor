using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261214175027_UniverseAdminLabel : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AdminLabel",
            table: "Universes",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AdminLabel",
            table: "Universes");
    }
}
