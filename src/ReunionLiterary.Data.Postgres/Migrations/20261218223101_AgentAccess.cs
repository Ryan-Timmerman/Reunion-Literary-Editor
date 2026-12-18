using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261218223101_AgentAccess : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "AgentTokenId",
            table: "NodeRevisions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsAgentUndo",
            table: "NodeRevisions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<Guid>(
            name: "AgentTokenId",
            table: "DocumentRevisions",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "IsAgentUndo",
            table: "DocumentRevisions",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "AgentPurges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                Since = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PurgedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                PurgedBy = table.Column<Guid>(type: "uuid", nullable: false),
                NodeRevisionCount = table.Column<int>(type: "integer", nullable: false),
                DocumentRevisionCount = table.Column<int>(type: "integer", nullable: false),
                NodeCount = table.Column<int>(type: "integer", nullable: false),
                SkippedCount = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AgentPurges", x => x.Id);
                table.ForeignKey(
                    name: "FK_AgentPurges_Users_PurgedBy",
                    column: x => x.PurgedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AgentTokens",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                TokenHash = table.Column<string>(type: "text", nullable: false),
                RoleCap = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RevokedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AgentTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_AgentTokens_Users_RevokedBy",
                    column: x => x.RevokedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AgentTokens_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UniverseAgentAccess",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                State = table.Column<int>(type: "integer", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseAgentAccess", x => x.Id);
                table.ForeignKey(
                    name: "FK_UniverseAgentAccess_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseAgentAccess_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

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

        migrationBuilder.CreateIndex(
            name: "IX_AgentPurges_PurgedBy",
            table: "AgentPurges",
            column: "PurgedBy");

        migrationBuilder.CreateIndex(
            name: "IX_AgentPurges_UniverseId",
            table: "AgentPurges",
            column: "UniverseId");

        migrationBuilder.CreateIndex(
            name: "IX_AgentTokens_RevokedBy",
            table: "AgentTokens",
            column: "RevokedBy");

        migrationBuilder.CreateIndex(
            name: "IX_AgentTokens_TokenHash",
            table: "AgentTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AgentTokens_UserId",
            table: "AgentTokens",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseAgentAccess_Current",
            table: "UniverseAgentAccess",
            column: "UniverseId",
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseAgentAccess_EditedBy",
            table: "UniverseAgentAccess",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseAgentAccess_State_ValidTo",
            table: "UniverseAgentAccess",
            columns: new[] { "State", "ValidTo" });

        // Written by hand (W-14): row-level security for the new tables and the purge function.
        migrationBuilder.Sql(AgentAccessSql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AgentAccessSql.Down());

        migrationBuilder.DropTable(
            name: "AgentPurges");

        migrationBuilder.DropTable(
            name: "AgentTokens");

        migrationBuilder.DropTable(
            name: "UniverseAgentAccess");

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
