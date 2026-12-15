using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261215170703_NodeDates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "DateMode",
            table: "NodeTypes",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "EndText",
            table: "NodeRevisions",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "StartText",
            table: "NodeRevisions",
            type: "TEXT",
            nullable: false,
            defaultValue: "");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DateMode",
            table: "NodeTypes");

        migrationBuilder.DropColumn(
            name: "EndText",
            table: "NodeRevisions");

        migrationBuilder.DropColumn(
            name: "StartText",
            table: "NodeRevisions");
    }
}
