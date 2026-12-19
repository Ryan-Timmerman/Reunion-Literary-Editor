using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261219132732_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Users",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Users", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Universes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OwnerUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                RootNodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                CreatedFromTemplateId = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedFromUniverseId = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                CreatedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                ArchivedAt = table.Column<string>(type: "TEXT", nullable: true),
                ArchivedBy = table.Column<Guid>(type: "TEXT", nullable: true),
                AdminLabel = table.Column<string>(type: "TEXT", nullable: true),
                SearchIndexVersion = table.Column<int>(type: "INTEGER", nullable: false),
                StructureVersion = table.Column<int>(type: "INTEGER", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: true),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false),
                IsBuiltIn = table.Column<bool>(type: "INTEGER", nullable: false),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                Definition = table.Column<string>(type: "TEXT", nullable: false),
                DefinitionVersion = table.Column<int>(type: "INTEGER", nullable: false),
                SourceUniverseId = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<string>(type: "TEXT", nullable: false),
                CreatedBy = table.Column<Guid>(type: "TEXT", nullable: true)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<string>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<string>(type: "TEXT", nullable: false)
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
            name: "ReferenceTypes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                SystemKey = table.Column<string>(type: "TEXT", nullable: true),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                ForwardLabel = table.Column<string>(type: "TEXT", nullable: false),
                ReverseLabel = table.Column<string>(type: "TEXT", nullable: false),
                ColorHex = table.Column<string>(type: "TEXT", nullable: true),
                Icon = table.Column<string>(type: "TEXT", nullable: true),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                IsDirectional = table.Column<bool>(type: "INTEGER", nullable: false),
                IsTimed = table.Column<bool>(type: "INTEGER", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                Slot = table.Column<int>(type: "INTEGER", nullable: false),
                ColorHex = table.Column<string>(type: "TEXT", nullable: false),
                Label = table.Column<string>(type: "TEXT", nullable: true),
                ValidFrom = table.Column<string>(type: "TEXT", nullable: false),
                ValidTo = table.Column<string>(type: "TEXT", nullable: true),
                EditedBy = table.Column<Guid>(type: "TEXT", nullable: false)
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
            name: "UniverseSettings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<string>(type: "TEXT", nullable: false),
                ValidFrom = table.Column<string>(type: "TEXT", nullable: false),
                ValidTo = table.Column<string>(type: "TEXT", nullable: true),
                EditedBy = table.Column<Guid>(type: "TEXT", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Icon = table.Column<string>(type: "TEXT", nullable: true),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                Kind = table.Column<int>(type: "INTEGER", nullable: false),
                FilterReferenceTypeId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UniverseViews", x => x.Id);
                table.UniqueConstraint("AK_UniverseViews_UniverseId_Id", x => new { x.UniverseId, x.Id });
                table.ForeignKey(
                    name: "FK_UniverseViews_ReferenceTypes_UniverseId_FilterReferenceTypeId",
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                SystemKey = table.Column<string>(type: "TEXT", nullable: true),
                IsSystem = table.Column<bool>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                PluralName = table.Column<string>(type: "TEXT", nullable: false),
                DefaultNewName = table.Column<string>(type: "TEXT", nullable: false),
                HasDocument = table.Column<bool>(type: "INTEGER", nullable: false),
                DateMode = table.Column<int>(type: "INTEGER", nullable: false),
                ViewId = table.Column<Guid>(type: "TEXT", nullable: true),
                SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                ColorHex = table.Column<string>(type: "TEXT", nullable: false),
                Icon = table.Column<string>(type: "TEXT", nullable: true),
                DefaultTagShape = table.Column<int>(type: "INTEGER", nullable: false),
                DefaultTagFill = table.Column<int>(type: "INTEGER", nullable: false),
                DefaultTagStroke = table.Column<int>(type: "INTEGER", nullable: false),
                DefaultTagBackground = table.Column<int>(type: "INTEGER", nullable: false),
                ManuscriptRole = table.Column<int>(type: "INTEGER", nullable: false),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                NodeTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<string>(type: "TEXT", nullable: false),
                CreatedBy = table.Column<Guid>(type: "TEXT", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ParentNodeTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                ChildNodeTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                MinChildren = table.Column<int>(type: "INTEGER", nullable: false),
                MaxChildren = table.Column<int>(type: "INTEGER", nullable: true),
                AutoCreate = table.Column<bool>(type: "INTEGER", nullable: false),
                ChildrenOrdering = table.Column<int>(type: "INTEGER", nullable: false),
                ChildDisplay = table.Column<int>(type: "INTEGER", nullable: false),
                CreateLabel = table.Column<string>(type: "TEXT", nullable: true),
                ColorHex = table.Column<string>(type: "TEXT", nullable: true),
                Icon = table.Column<string>(type: "TEXT", nullable: true),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReferenceTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                SourceNodeTypeId = table.Column<Guid>(type: "TEXT", nullable: true),
                TargetNodeTypeId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsArchived = table.Column<bool>(type: "INTEGER", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                NodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ContentHtml = table.Column<string>(type: "TEXT", nullable: false),
                PlainText = table.Column<string>(type: "TEXT", nullable: false),
                WordCount = table.Column<int>(type: "INTEGER", nullable: false),
                ValidFrom = table.Column<string>(type: "TEXT", nullable: false),
                ValidTo = table.Column<string>(type: "TEXT", nullable: true),
                EditedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "INTEGER", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                SourceNodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                TargetNodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReferenceTypeId = table.Column<Guid>(type: "TEXT", nullable: false),
                StartText = table.Column<string>(type: "TEXT", nullable: false),
                EndText = table.Column<string>(type: "TEXT", nullable: false),
                ValidFrom = table.Column<string>(type: "TEXT", nullable: false),
                ValidTo = table.Column<string>(type: "TEXT", nullable: true),
                CreatedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                EndedBy = table.Column<Guid>(type: "TEXT", nullable: true),
                AgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "INTEGER", nullable: false),
                EndedByAgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsEndedByAgentUndo = table.Column<bool>(type: "INTEGER", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                NodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ParentNodeId = table.Column<Guid>(type: "TEXT", nullable: true),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                Description = table.Column<string>(type: "TEXT", nullable: false),
                TagShape = table.Column<int>(type: "INTEGER", nullable: false),
                TagFill = table.Column<int>(type: "INTEGER", nullable: false),
                TagStroke = table.Column<int>(type: "INTEGER", nullable: false),
                TagBackground = table.Column<int>(type: "INTEGER", nullable: false),
                StartText = table.Column<string>(type: "TEXT", nullable: false),
                EndText = table.Column<string>(type: "TEXT", nullable: false),
                Sort = table.Column<string>(type: "TEXT", nullable: false),
                IsDeleted = table.Column<bool>(type: "INTEGER", nullable: false),
                ValidFrom = table.Column<string>(type: "TEXT", nullable: false),
                ValidTo = table.Column<string>(type: "TEXT", nullable: true),
                EditedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "INTEGER", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                NodeId = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                BaseDocumentRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                ContentHtml = table.Column<string>(type: "TEXT", nullable: false),
                WordCount = table.Column<int>(type: "INTEGER", nullable: false),
                SavedAt = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentAutoSaves", x => x.Id);
                table.ForeignKey(
                    name: "FK_DocumentAutoSaves_DocumentRevisions_UniverseId_BaseDocumentRevisionId",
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                DocumentRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                UniverseId = table.Column<Guid>(type: "TEXT", nullable: false),
                Text = table.Column<string>(type: "TEXT", nullable: false),
                ValidFrom = table.Column<string>(type: "TEXT", nullable: false),
                ValidTo = table.Column<string>(type: "TEXT", nullable: true),
                EditedBy = table.Column<Guid>(type: "TEXT", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsAgentUndo = table.Column<bool>(type: "INTEGER", nullable: false),
                EndedByAgentTokenId = table.Column<Guid>(type: "TEXT", nullable: true),
                IsEndedByAgentUndo = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DocumentVersionTags", x => x.Id);
                table.ForeignKey(
                    name: "FK_DocumentVersionTags_DocumentRevisions_UniverseId_DocumentRevisionId",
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

        // The full-text search index (A.8): two FTS5 tables, written by hand because EF can't map virtual tables (they are not in the
        // model snapshot). The index text is made in C# by SearchText (words and stems, no accents), so plain unicode61 only splits it.
        // The ID columns are UNINDEXED: stored with the row, never searched. The start-up pass fills them per universe.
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
        migrationBuilder.Sql("""DROP TABLE "SearchNames";""");
        migrationBuilder.Sql("""DROP TABLE "SearchDocuments";""");
        migrationBuilder.DropTable(
            name: "DocumentAutoSaves");

        migrationBuilder.DropTable(
            name: "DocumentVersionTags");

        migrationBuilder.DropTable(
            name: "NodeReferences");

        migrationBuilder.DropTable(
            name: "NodeRevisions");

        migrationBuilder.DropTable(
            name: "NodeTypeChildRules");

        migrationBuilder.DropTable(
            name: "ReferenceTypeRules");

        migrationBuilder.DropTable(
            name: "TagPalette");

        migrationBuilder.DropTable(
            name: "UniverseSettings");

        migrationBuilder.DropTable(
            name: "UniverseTemplates");

        migrationBuilder.DropTable(
            name: "UserPreferences");

        migrationBuilder.DropTable(
            name: "DocumentRevisions");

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
