using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261215152831_ReferencePeriods : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_NodeReferences_Source_Target_Type_Current",
            table: "NodeReferences");

        migrationBuilder.AddColumn<bool>(
            name: "IsDirectional",
            table: "ReferenceTypes",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsTimed",
            table: "ReferenceTypes",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<string>(
            name: "EndText",
            table: "NodeReferences",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "StartText",
            table: "NodeReferences",
            type: "text",
            nullable: false,
            defaultValue: "");

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_Source_Target_Type_Current",
            table: "NodeReferences",
            columns: new[] { "SourceNodeId", "TargetNodeId", "ReferenceTypeId" },
            filter: "\"ValidTo\" IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_NodeReferences_Source_Target_Type_Current",
            table: "NodeReferences");

        migrationBuilder.DropColumn(
            name: "IsDirectional",
            table: "ReferenceTypes");

        migrationBuilder.DropColumn(
            name: "IsTimed",
            table: "ReferenceTypes");

        migrationBuilder.DropColumn(
            name: "EndText",
            table: "NodeReferences");

        migrationBuilder.DropColumn(
            name: "StartText",
            table: "NodeReferences");

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_Source_Target_Type_Current",
            table: "NodeReferences",
            columns: new[] { "SourceNodeId", "TargetNodeId", "ReferenceTypeId" },
            unique: true,
            filter: "\"ValidTo\" IS NULL");
    }
}
