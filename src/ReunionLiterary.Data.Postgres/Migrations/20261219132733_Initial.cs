using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261219132733_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                RetiredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.Id);
            });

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
                SkippedCount = table.Column<int>(type: "integer", nullable: false),
                LinkCount = table.Column<int>(type: "integer", nullable: false),
                LabelCount = table.Column<int>(type: "integer", nullable: false)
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
            name: "Universes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OwnerUserId = table.Column<Guid>(type: "uuid", nullable: false),
                RootNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedFromTemplateId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedFromUniverseId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                ArchivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ArchivedBy = table.Column<Guid>(type: "uuid", nullable: true),
                AdminLabel = table.Column<string>(type: "text", nullable: true),
                SearchIndexVersion = table.Column<int>(type: "integer", nullable: false),
                StructureVersion = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Universes", x => x.Id);
                table.ForeignKey(
                    name: "FK_Universes_Users_ArchivedBy",
                    column: x => x.ArchivedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Universes_Users_CreatedBy",
                    column: x => x.CreatedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Universes_Users_OwnerUserId",
                    column: x => x.OwnerUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UniverseTemplates",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "text", nullable: true),
                Name = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "text", nullable: false),
                IsBuiltIn = table.Column<bool>(type: "boolean", nullable: false),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                Definition = table.Column<string>(type: "text", nullable: false),
                DefinitionVersion = table.Column<int>(type: "integer", nullable: false),
                SourceUniverseId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseTemplates", x => x.Id);
                table.ForeignKey(
                    name: "FK_UniverseTemplates_Users_CreatedBy",
                    column: x => x.CreatedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UserPreferences",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserPreferences", x => x.Id);
                table.ForeignKey(
                    name: "FK_UserPreferences_Users_UserId",
                    column: x => x.UserId,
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

        migrationBuilder.CreateTable(
            name: "ReferenceTypes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                SystemKey = table.Column<string>(type: "text", nullable: true),
                Name = table.Column<string>(type: "text", nullable: false),
                ForwardLabel = table.Column<string>(type: "text", nullable: false),
                ReverseLabel = table.Column<string>(type: "text", nullable: false),
                ColorHex = table.Column<string>(type: "text", nullable: true),
                Icon = table.Column<string>(type: "text", nullable: true),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                IsDirectional = table.Column<bool>(type: "boolean", nullable: false),
                IsTimed = table.Column<bool>(type: "boolean", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReferenceTypes", x => x.Id);
                table.UniqueConstraint("AK_ReferenceTypes_UniverseId_Id", x => new { x.UniverseId, x.Id });
                table.ForeignKey(
                    name: "FK_ReferenceTypes_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TagPalette",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                Slot = table.Column<int>(type: "integer", nullable: false),
                ColorHex = table.Column<string>(type: "text", nullable: false),
                Label = table.Column<string>(type: "text", nullable: true),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TagPalette", x => x.Id);
                table.ForeignKey(
                    name: "FK_TagPalette_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_TagPalette_Users_EditedBy",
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
            name: "UniverseSettings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false),
                Value = table.Column<string>(type: "text", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseSettings", x => x.Id);
                table.ForeignKey(
                    name: "FK_UniverseSettings_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseSettings_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "UniverseViews",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                Icon = table.Column<string>(type: "text", nullable: true),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                FilterReferenceTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseViews", x => x.Id);
                table.UniqueConstraint("AK_UniverseViews_UniverseId_Id", x => new { x.UniverseId, x.Id });
                table.ForeignKey(
                    name: "FK_UniverseViews_ReferenceTypes_UniverseId_FilterReferenceType~",
                    columns: x => new { x.UniverseId, x.FilterReferenceTypeId },
                    principalTable: "ReferenceTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_UniverseViews_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NodeTypes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                SystemKey = table.Column<string>(type: "text", nullable: true),
                IsSystem = table.Column<bool>(type: "boolean", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false),
                PluralName = table.Column<string>(type: "text", nullable: false),
                DefaultNewName = table.Column<string>(type: "text", nullable: false),
                HasDocument = table.Column<bool>(type: "boolean", nullable: false),
                DateMode = table.Column<int>(type: "integer", nullable: false),
                ViewId = table.Column<Guid>(type: "uuid", nullable: true),
                SortOrder = table.Column<int>(type: "integer", nullable: false),
                ColorHex = table.Column<string>(type: "text", nullable: false),
                Icon = table.Column<string>(type: "text", nullable: true),
                DefaultTagShape = table.Column<int>(type: "integer", nullable: false),
                DefaultTagFill = table.Column<int>(type: "integer", nullable: false),
                DefaultTagStroke = table.Column<int>(type: "integer", nullable: false),
                DefaultTagBackground = table.Column<int>(type: "integer", nullable: false),
                ManuscriptRole = table.Column<int>(type: "integer", nullable: false),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                Key = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NodeTypes", x => x.Id);
                table.UniqueConstraint("AK_NodeTypes_UniverseId_Id", x => new { x.UniverseId, x.Id });
                table.ForeignKey(
                    name: "FK_NodeTypes_UniverseViews_UniverseId_ViewId",
                    columns: x => new { x.UniverseId, x.ViewId },
                    principalTable: "UniverseViews",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeTypes_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Nodes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                NodeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Nodes", x => x.Id);
                table.UniqueConstraint("AK_Nodes_UniverseId_Id", x => new { x.UniverseId, x.Id });
                table.ForeignKey(
                    name: "FK_Nodes_NodeTypes_UniverseId_NodeTypeId",
                    columns: x => new { x.UniverseId, x.NodeTypeId },
                    principalTable: "NodeTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Nodes_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Nodes_Users_CreatedBy",
                    column: x => x.CreatedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NodeTypeChildRules",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                ParentNodeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                ChildNodeTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                MinChildren = table.Column<int>(type: "integer", nullable: false),
                MaxChildren = table.Column<int>(type: "integer", nullable: true),
                AutoCreate = table.Column<bool>(type: "boolean", nullable: false),
                ChildrenOrdering = table.Column<int>(type: "integer", nullable: false),
                ChildDisplay = table.Column<int>(type: "integer", nullable: false),
                CreateLabel = table.Column<string>(type: "text", nullable: true),
                ColorHex = table.Column<string>(type: "text", nullable: true),
                Icon = table.Column<string>(type: "text", nullable: true),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NodeTypeChildRules", x => x.Id);
                table.ForeignKey(
                    name: "FK_NodeTypeChildRules_NodeTypes_UniverseId_ChildNodeTypeId",
                    columns: x => new { x.UniverseId, x.ChildNodeTypeId },
                    principalTable: "NodeTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeTypeChildRules_NodeTypes_UniverseId_ParentNodeTypeId",
                    columns: x => new { x.UniverseId, x.ParentNodeTypeId },
                    principalTable: "NodeTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeTypeChildRules_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ReferenceTypeRules",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReferenceTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceNodeTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetNodeTypeId = table.Column<Guid>(type: "uuid", nullable: true),
                IsArchived = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReferenceTypeRules", x => x.Id);
                table.ForeignKey(
                    name: "FK_ReferenceTypeRules_NodeTypes_UniverseId_SourceNodeTypeId",
                    columns: x => new { x.UniverseId, x.SourceNodeTypeId },
                    principalTable: "NodeTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReferenceTypeRules_NodeTypes_UniverseId_TargetNodeTypeId",
                    columns: x => new { x.UniverseId, x.TargetNodeTypeId },
                    principalTable: "NodeTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReferenceTypeRules_ReferenceTypes_UniverseId_ReferenceTypeId",
                    columns: x => new { x.UniverseId, x.ReferenceTypeId },
                    principalTable: "ReferenceTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ReferenceTypeRules_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DocumentRevisions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NodeId = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                ContentHtml = table.Column<string>(type: "text", nullable: false),
                PlainText = table.Column<string>(type: "text", nullable: false),
                WordCount = table.Column<int>(type: "integer", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "boolean", nullable: false),
                SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentRevisions", x => x.Id);
                table.UniqueConstraint("AK_DocumentRevisions_UniverseId_Id", x => new { x.UniverseId, x.Id });
                table.ForeignKey(
                    name: "FK_DocumentRevisions_Nodes_UniverseId_NodeId",
                    columns: x => new { x.UniverseId, x.NodeId },
                    principalTable: "Nodes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentRevisions_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentRevisions_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NodeReferences",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                ReferenceTypeId = table.Column<Guid>(type: "uuid", nullable: false),
                StartText = table.Column<string>(type: "text", nullable: false),
                EndText = table.Column<string>(type: "text", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                EndedBy = table.Column<Guid>(type: "uuid", nullable: true),
                AgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "boolean", nullable: false),
                EndedByAgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsEndedByAgentUndo = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NodeReferences", x => x.Id);
                table.ForeignKey(
                    name: "FK_NodeReferences_Nodes_UniverseId_SourceNodeId",
                    columns: x => new { x.UniverseId, x.SourceNodeId },
                    principalTable: "Nodes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeReferences_Nodes_UniverseId_TargetNodeId",
                    columns: x => new { x.UniverseId, x.TargetNodeId },
                    principalTable: "Nodes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeReferences_ReferenceTypes_UniverseId_ReferenceTypeId",
                    columns: x => new { x.UniverseId, x.ReferenceTypeId },
                    principalTable: "ReferenceTypes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeReferences_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeReferences_Users_CreatedBy",
                    column: x => x.CreatedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeReferences_Users_EndedBy",
                    column: x => x.EndedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "NodeRevisions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NodeId = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                ParentNodeId = table.Column<Guid>(type: "uuid", nullable: true),
                Name = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "text", nullable: false),
                TagShape = table.Column<int>(type: "integer", nullable: false),
                TagFill = table.Column<int>(type: "integer", nullable: false),
                TagStroke = table.Column<int>(type: "integer", nullable: false),
                TagBackground = table.Column<int>(type: "integer", nullable: false),
                StartText = table.Column<string>(type: "text", nullable: false),
                EndText = table.Column<string>(type: "text", nullable: false),
                Sort = table.Column<string>(type: "text", nullable: false, collation: "C"),
                IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "boolean", nullable: false),
                SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NodeRevisions", x => x.Id);
                table.ForeignKey(
                    name: "FK_NodeRevisions_Nodes_UniverseId_NodeId",
                    columns: x => new { x.UniverseId, x.NodeId },
                    principalTable: "Nodes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeRevisions_Nodes_UniverseId_ParentNodeId",
                    columns: x => new { x.UniverseId, x.ParentNodeId },
                    principalTable: "Nodes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeRevisions_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_NodeRevisions_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DocumentAutoSaves",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                NodeId = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                BaseDocumentRevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                ContentHtml = table.Column<string>(type: "text", nullable: false),
                WordCount = table.Column<int>(type: "integer", nullable: false),
                SavedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentAutoSaves", x => x.Id);
                table.ForeignKey(
                    name: "FK_DocumentAutoSaves_DocumentRevisions_UniverseId_BaseDocument~",
                    columns: x => new { x.UniverseId, x.BaseDocumentRevisionId },
                    principalTable: "DocumentRevisions",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentAutoSaves_Nodes_UniverseId_NodeId",
                    columns: x => new { x.UniverseId, x.NodeId },
                    principalTable: "Nodes",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentAutoSaves_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentAutoSaves_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DocumentVersionTags",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DocumentRevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: false),
                Text = table.Column<string>(type: "text", nullable: false),
                ValidFrom = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ValidTo = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                EditedBy = table.Column<Guid>(type: "uuid", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "boolean", nullable: false),
                EndedByAgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                IsEndedByAgentUndo = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentVersionTags", x => x.Id);
                table.ForeignKey(
                    name: "FK_DocumentVersionTags_DocumentRevisions_UniverseId_DocumentRe~",
                    columns: x => new { x.UniverseId, x.DocumentRevisionId },
                    principalTable: "DocumentRevisions",
                    principalColumns: new[] { "UniverseId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentVersionTags_Universes_UniverseId",
                    column: x => x.UniverseId,
                    principalTable: "Universes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_DocumentVersionTags_Users_EditedBy",
                    column: x => x.EditedBy,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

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
            name: "IX_DocumentAutoSaves_NodeId_UserId",
            table: "DocumentAutoSaves",
            columns: new[] { "NodeId", "UserId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAutoSaves_UniverseId",
            table: "DocumentAutoSaves",
            column: "UniverseId");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAutoSaves_UniverseId_BaseDocumentRevisionId",
            table: "DocumentAutoSaves",
            columns: new[] { "UniverseId", "BaseDocumentRevisionId" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAutoSaves_UniverseId_NodeId",
            table: "DocumentAutoSaves",
            columns: new[] { "UniverseId", "NodeId" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentAutoSaves_UserId",
            table: "DocumentAutoSaves",
            column: "UserId");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_Agent",
            table: "DocumentRevisions",
            columns: new[] { "UniverseId", "AgentTokenId", "ValidFrom" },
            filter: "\"AgentTokenId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_EditedBy",
            table: "DocumentRevisions",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_NodeId_Current",
            table: "DocumentRevisions",
            column: "NodeId",
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_NodeId_ValidFrom",
            table: "DocumentRevisions",
            columns: new[] { "NodeId", "ValidFrom" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_SearchVector",
            table: "DocumentRevisions",
            column: "SearchVector")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_UniverseId_NodeId",
            table: "DocumentRevisions",
            columns: new[] { "UniverseId", "NodeId" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentRevisions_UniverseId_ValidTo",
            table: "DocumentRevisions",
            columns: new[] { "UniverseId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersionTags_DocumentRevisionId_Current",
            table: "DocumentVersionTags",
            column: "DocumentRevisionId",
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersionTags_EditedBy",
            table: "DocumentVersionTags",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersionTags_UniverseId",
            table: "DocumentVersionTags",
            column: "UniverseId");

        migrationBuilder.CreateIndex(
            name: "IX_DocumentVersionTags_UniverseId_DocumentRevisionId",
            table: "DocumentVersionTags",
            columns: new[] { "UniverseId", "DocumentRevisionId" });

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
            name: "IX_NodeReferences_CreatedBy",
            table: "NodeReferences",
            column: "CreatedBy");

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_EndedBy",
            table: "NodeReferences",
            column: "EndedBy");

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_Source_Target_Type_Current",
            table: "NodeReferences",
            columns: new[] { "SourceNodeId", "TargetNodeId", "ReferenceTypeId" },
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_SourceNodeId_ValidTo",
            table: "NodeReferences",
            columns: new[] { "SourceNodeId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_TargetNodeId_ValidTo",
            table: "NodeReferences",
            columns: new[] { "TargetNodeId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_UniverseId_ReferenceTypeId",
            table: "NodeReferences",
            columns: new[] { "UniverseId", "ReferenceTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_UniverseId_SourceNodeId",
            table: "NodeReferences",
            columns: new[] { "UniverseId", "SourceNodeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_UniverseId_TargetNodeId",
            table: "NodeReferences",
            columns: new[] { "UniverseId", "TargetNodeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeReferences_UniverseId_ValidTo",
            table: "NodeReferences",
            columns: new[] { "UniverseId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_Agent",
            table: "NodeRevisions",
            columns: new[] { "UniverseId", "AgentTokenId", "ValidFrom" },
            filter: "\"AgentTokenId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_EditedBy",
            table: "NodeRevisions",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_NodeId_Current",
            table: "NodeRevisions",
            column: "NodeId",
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_NodeId_ValidFrom",
            table: "NodeRevisions",
            columns: new[] { "NodeId", "ValidFrom" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_ParentNodeId_ValidTo",
            table: "NodeRevisions",
            columns: new[] { "ParentNodeId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_SearchVector",
            table: "NodeRevisions",
            column: "SearchVector")
            .Annotation("Npgsql:IndexMethod", "gin");

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_UniverseId_NodeId",
            table: "NodeRevisions",
            columns: new[] { "UniverseId", "NodeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_UniverseId_ParentNodeId",
            table: "NodeRevisions",
            columns: new[] { "UniverseId", "ParentNodeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeRevisions_UniverseId_ValidTo",
            table: "NodeRevisions",
            columns: new[] { "UniverseId", "ValidTo" });

        migrationBuilder.CreateIndex(
            name: "IX_Nodes_CreatedBy",
            table: "Nodes",
            column: "CreatedBy");

        migrationBuilder.CreateIndex(
            name: "IX_Nodes_UniverseId_NodeTypeId",
            table: "Nodes",
            columns: new[] { "UniverseId", "NodeTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypeChildRules_ParentNodeTypeId_ChildNodeTypeId",
            table: "NodeTypeChildRules",
            columns: new[] { "ParentNodeTypeId", "ChildNodeTypeId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypeChildRules_UniverseId_ChildNodeTypeId",
            table: "NodeTypeChildRules",
            columns: new[] { "UniverseId", "ChildNodeTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypeChildRules_UniverseId_ParentNodeTypeId",
            table: "NodeTypeChildRules",
            columns: new[] { "UniverseId", "ParentNodeTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypes_UniverseId_Key",
            table: "NodeTypes",
            columns: new[] { "UniverseId", "Key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypes_UniverseId_SystemKey",
            table: "NodeTypes",
            columns: new[] { "UniverseId", "SystemKey" },
            unique: true,
            filter: "\"SystemKey\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypes_UniverseId_ViewId",
            table: "NodeTypes",
            columns: new[] { "UniverseId", "ViewId" });

        migrationBuilder.CreateIndex(
            name: "IX_NodeTypes_ViewId",
            table: "NodeTypes",
            column: "ViewId");

        migrationBuilder.CreateIndex(
            name: "IX_ReferenceTypeRules_UniverseId_ReferenceTypeId",
            table: "ReferenceTypeRules",
            columns: new[] { "UniverseId", "ReferenceTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_ReferenceTypeRules_UniverseId_SourceNodeTypeId",
            table: "ReferenceTypeRules",
            columns: new[] { "UniverseId", "SourceNodeTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_ReferenceTypeRules_UniverseId_TargetNodeTypeId",
            table: "ReferenceTypeRules",
            columns: new[] { "UniverseId", "TargetNodeTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_ReferenceTypes_UniverseId_Key",
            table: "ReferenceTypes",
            columns: new[] { "UniverseId", "Key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ReferenceTypes_UniverseId_SystemKey",
            table: "ReferenceTypes",
            columns: new[] { "UniverseId", "SystemKey" },
            unique: true,
            filter: "\"SystemKey\" IS NOT NULL");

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
            name: "IX_TagPalette_EditedBy",
            table: "TagPalette",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_TagPalette_UniverseId_Slot_Current",
            table: "TagPalette",
            columns: new[] { "UniverseId", "Slot" },
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseAccess_UniverseId",
            table: "UniverseAccess",
            column: "UniverseId");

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

        migrationBuilder.CreateIndex(
            name: "IX_Universes_ArchivedBy",
            table: "Universes",
            column: "ArchivedBy");

        migrationBuilder.CreateIndex(
            name: "IX_Universes_CreatedBy",
            table: "Universes",
            column: "CreatedBy");

        migrationBuilder.CreateIndex(
            name: "IX_Universes_OwnerUserId",
            table: "Universes",
            column: "OwnerUserId");

        migrationBuilder.CreateIndex(
            name: "IX_Universes_RootNodeId",
            table: "Universes",
            column: "RootNodeId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_UniverseSettings_EditedBy",
            table: "UniverseSettings",
            column: "EditedBy");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseSettings_UniverseId_Key_Current",
            table: "UniverseSettings",
            columns: new[] { "UniverseId", "Key" },
            unique: true,
            filter: "\"ValidTo\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseTemplates_CreatedBy",
            table: "UniverseTemplates",
            column: "CreatedBy");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseTemplates_Key",
            table: "UniverseTemplates",
            column: "Key",
            unique: true,
            filter: "\"Key\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UniverseViews_UniverseId_FilterReferenceTypeId",
            table: "UniverseViews",
            columns: new[] { "UniverseId", "FilterReferenceTypeId" });

        migrationBuilder.CreateIndex(
            name: "IX_UniverseViews_UniverseId_Key",
            table: "UniverseViews",
            columns: new[] { "UniverseId", "Key" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_UserPreferences_UserId_Key",
            table: "UserPreferences",
            columns: new[] { "UserId", "Key" },
            unique: true);

        // Hand-written, run after the tables exist: EF has no model for row-level security, roles or functions, and `dotnet ef migrations add`
        // won't write them. Keep these calls, in this order, when recreating this migration; a later change to them is a new migration.
        // Row-level security, the recompute of UniverseAccess and the roles (A.11).
        migrationBuilder.Sql(RowLevelSecuritySql.Up());
        // Administrators read every universe's structure, palette and settings, never its content (F-111.1).
        migrationBuilder.Sql(RowLevelSecuritySql.AdminStructureReadUp());
        // The structure editor's counts, readable by an administrator without access to the universe.
        migrationBuilder.Sql(RowLevelSecuritySql.StructureUsageUp());
        migrationBuilder.Sql(GlobalVisibilitySql.Up());
        migrationBuilder.Sql(GuestReadOnlySql.Up());
        // Agent access (W-14), then what later reviews and features changed in it. Each replaces some of what the ones before it made.
        migrationBuilder.Sql(AgentAccessSql.Up());
        migrationBuilder.Sql(AgentAccessFixesSql.Up());
        migrationBuilder.Sql(AgentAccessSql.UnwindFixesUp());
        migrationBuilder.Sql(AgentLinksSql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(AgentLinksSql.Down());
        migrationBuilder.Sql(AgentAccessSql.UnwindFixesDown());
        migrationBuilder.Sql(AgentAccessFixesSql.Down());
        migrationBuilder.Sql(AgentAccessSql.Down());
        migrationBuilder.Sql(GuestReadOnlySql.Down());
        migrationBuilder.Sql(GlobalVisibilitySql.Down());
        migrationBuilder.Sql(RowLevelSecuritySql.StructureUsageDown());
        migrationBuilder.Sql(RowLevelSecuritySql.AdminStructureReadDown());
        migrationBuilder.Sql(RowLevelSecuritySql.Down());

        migrationBuilder.DropTable(
            name: "AgentPurges");

        migrationBuilder.DropTable(
            name: "AgentTokens");

        migrationBuilder.DropTable(
            name: "DocumentAutoSaves");

        migrationBuilder.DropTable(
            name: "DocumentVersionTags");

        migrationBuilder.DropTable(
            name: "GroupMemberships");

        migrationBuilder.DropTable(
            name: "Invites");

        migrationBuilder.DropTable(
            name: "NodeReferences");

        migrationBuilder.DropTable(
            name: "NodeRevisions");

        migrationBuilder.DropTable(
            name: "NodeTypeChildRules");

        migrationBuilder.DropTable(
            name: "ReferenceTypeRules");

        migrationBuilder.DropTable(
            name: "ServerSettings");

        migrationBuilder.DropTable(
            name: "TagPalette");

        migrationBuilder.DropTable(
            name: "UniverseAccess");

        migrationBuilder.DropTable(
            name: "UniverseAgentAccess");

        migrationBuilder.DropTable(
            name: "UniverseGrants");

        migrationBuilder.DropTable(
            name: "UniverseOwnerChanges");

        migrationBuilder.DropTable(
            name: "UniverseSettings");

        migrationBuilder.DropTable(
            name: "UniverseTemplates");

        migrationBuilder.DropTable(
            name: "UserPreferences");

        migrationBuilder.DropTable(
            name: "DocumentRevisions");

        migrationBuilder.DropTable(
            name: "Groups");

        migrationBuilder.DropTable(
            name: "Nodes");

        migrationBuilder.DropTable(
            name: "NodeTypes");

        migrationBuilder.DropTable(
            name: "UniverseViews");

        migrationBuilder.DropTable(
            name: "ReferenceTypes");

        migrationBuilder.DropTable(
            name: "Universes");

        migrationBuilder.DropTable(
            name: "Users");
    }
}
