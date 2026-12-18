using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261218223059_AgentAccess : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "AgentTokenId",
            table: "NodeRevisions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsAgentUndo",
            table: "NodeRevisions",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "AgentTokenId",
            table: "DocumentRevisions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsAgentUndo",
            table: "DocumentRevisions",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_Agent",
            table: "NodeRevisions",
            columns: new[] { "UniverseId", "AgentTokenId", "ValidFrom" },
            filter: "\"AgentTokenId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_Agent",
            table: "DocumentRevisions",
            columns: new[] { "UniverseId", "AgentTokenId", "ValidFrom" },
            filter: "\"AgentTokenId\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_NodeRevisions_Agent",
            table: "NodeRevisions");

        migrationBuilder.DropIndex(
            name: "IX_DocumentRevisions_Agent",
            table: "DocumentRevisions");

        migrationBuilder.DropColumn(
            name: "AgentTokenId",
            table: "NodeRevisions");

        migrationBuilder.DropColumn(
            name: "IsAgentUndo",
            table: "NodeRevisions");

        migrationBuilder.DropColumn(
            name: "AgentTokenId",
            table: "DocumentRevisions");

        migrationBuilder.DropColumn(
            name: "IsAgentUndo",
            table: "DocumentRevisions");
    }
}
