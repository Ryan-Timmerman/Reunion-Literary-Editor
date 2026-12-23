using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261223205458_StructureDesigns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "StructureDesigns",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                AgentTokenId = table.Column<Guid>(type: "uuid", nullable: true),
                Name = table.Column<string>(type: "text", nullable: false),
                Description = table.Column<string>(type: "text", nullable: false),
                Definition = table.Column<string>(type: "text", nullable: false),
                DefinitionVersion = table.Column<int>(type: "integer", nullable: false),
                Version = table.Column<int>(type: "integer", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                UniverseId = table.Column<Guid>(type: "uuid", nullable: true),
                ShareHash = table.Column<string>(type: "text", nullable: true),
                ShareExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_StructureDesigns", x => x.Id);
                table.ForeignKey(
                    name: "FK_StructureDesigns_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_StructureDesigns_ShareHash",
            table: "StructureDesigns",
            column: "ShareHash",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_StructureDesigns_UserId_UsedAt",
            table: "StructureDesigns",
            columns: new[] { "UserId", "UsedAt" });

        migrationBuilder.Sql(StructureDesignSql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(StructureDesignSql.Down());

        migrationBuilder.DropTable(
            name: "StructureDesigns");
    }
}
