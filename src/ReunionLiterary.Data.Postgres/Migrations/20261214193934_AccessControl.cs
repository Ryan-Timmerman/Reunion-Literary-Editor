using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261214193934_AccessControl : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "RetiredAt",
            table: "Users",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AdminLabel",
            table: "Universes",
            type: "text",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "Groups",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Groups", x => x.Id);
                table.ForeignKey(
                    name: "FK_Groups_Users_CreatedBy",
                    column: x => x.CreatedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Invites",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                TargetUserId = table.Column<Guid>(type: "uuid", nullable: true),
                TokenHash = table.Column<string>(type: "text", nullable: false),
                GroupAssignments = table.Column<string>(type: "text", nullable: false),
                ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                UsedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Invites", x => x.Id);
                table.ForeignKey(
                    name: "FK_Invites_Users_CreatedBy",
                    column: x => x.CreatedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Invites_Users_TargetUserId",
                    column: x => x.TargetUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Invites_Users_UsedBy",
                    column: x => x.UsedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ServerSettings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ServerSettings", x => x.Id);
                table.ForeignKey(
                    name: "FK_ServerSettings_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UniverseAccess",
            columns: table => new
            {
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                Role = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseAccess", x => new { x.UserId, x.UniverseId });
                table.ForeignKey(
                    name: "FK_UniverseAccess_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseAccess_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UniverseGrants",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                AudienceType = table.Column<int>(type: "integer", nullable: false),
                AudienceId = table.Column<Guid>(type: "uuid", nullable: true),
                Role = table.Column<int>(type: "integer", nullable: false),
                IsAdminSelfGrant = table.Column<bool>(type: "boolean", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseGrants", x => x.Id);
                table.ForeignKey(
                    name: "FK_UniverseGrants_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseGrants_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UniverseOwnerChanges",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                PreviousOwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                NewOwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                ChangedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IsAdminSelfGrant = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseOwnerChanges", x => x.Id);
                table.ForeignKey(
                    name: "FK_UniverseOwnerChanges_Users_ChangedBy",
                    column: x => x.ChangedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseOwnerChanges_Users_NewOwnerId",
                    column: x => x.NewOwnerId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseOwnerChanges_Users_PreviousOwnerId",
                    column: x => x.PreviousOwnerId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "GroupMemberships",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                GroupId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Role = table.Column<int>(type: "integer", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_GroupMemberships", x => x.Id);
                table.ForeignKey(
                    name: "FK_GroupMemberships_Groups_GroupId",
                    column: x => x.GroupId,
                    principalTable: "Groups",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_GroupMemberships_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_GroupMemberships_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_GroupMemberships_EditedBy",
            table: "GroupMemberships",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_GroupMemberships_GroupId_UserId_Current",
            table: "GroupMemberships",
            columns: new[] { "GroupId", "UserId" },
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_GroupMemberships_UserId",
            table: "GroupMemberships",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_Groups_CreatedBy",
            table: "Groups",
            column: "CreatedBy");

        migrationBuilder.CreateIndex(
            name: "IX_Groups_Name",
            table: "Groups",
            column: "Name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Invites_CreatedBy",
            table: "Invites",
            column: "CreatedBy");

        migrationBuilder.CreateIndex(
            name: "IX_Invites_TargetUserId",
            table: "Invites",
            column: "TargetUserId");

        migrationBuilder.CreateIndex(
            name: "IX_Invites_TokenHash",
            table: "Invites",
            column: "TokenHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Invites_UsedBy",
            table: "Invites",
            column: "UsedBy");

        migrationBuilder.CreateIndex(
            name: "IX_ServerSettings_EditedBy",
            table: "ServerSettings",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_ServerSettings_Key_Current",
            table: "ServerSettings",
            column: "Key",
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseAccess_UniverseId",
            table: "UniverseAccess",
            column: "UniverseId");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseGrants_Audience_Current",
            table: "UniverseGrants",
            columns: new[] { "UniverseId", "AudienceType", "AudienceId" },
            unique: true,
            filter: "\"ValidTo\" IS NULL AND \"AudienceId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseGrants_AudienceType_AudienceId_ValidTo",
            table: "UniverseGrants",
            columns: new[] { "AudienceType", "AudienceId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_UniverseGrants_EditedBy",
            table: "UniverseGrants",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseGrants_Everyone_Current",
            table: "UniverseGrants",
            columns: new[] { "UniverseId", "AudienceType" },
            unique: true,
            filter: "\"ValidTo\" IS NULL AND \"AudienceId\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseOwnerChanges_ChangedBy",
            table: "UniverseOwnerChanges",
            column: "ChangedBy");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseOwnerChanges_NewOwnerId",
            table: "UniverseOwnerChanges",
            column: "NewOwnerId");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseOwnerChanges_PreviousOwnerId",
            table: "UniverseOwnerChanges",
            column: "PreviousOwnerId");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseOwnerChanges_UniverseId",
            table: "UniverseOwnerChanges",
            column: "UniverseId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "GroupMemberships");

        migrationBuilder.DropTable(
            name: "Invites");

        migrationBuilder.DropTable(
            name: "ServerSettings");

        migrationBuilder.DropTable(
            name: "UniverseAccess");

        migrationBuilder.DropTable(
            name: "UniverseGrants");

        migrationBuilder.DropTable(
            name: "UniverseOwnerChanges");

        migrationBuilder.DropTable(
            name: "Groups");

        migrationBuilder.DropColumn(
            name: "RetiredAt",
            table: "Users");

        migrationBuilder.DropColumn(
            name: "AdminLabel",
            table: "Universes");
    }
}
