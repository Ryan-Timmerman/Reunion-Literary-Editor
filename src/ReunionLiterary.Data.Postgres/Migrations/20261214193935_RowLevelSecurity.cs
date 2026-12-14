using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261214193935_RowLevelSecurity : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Row-level security, the recompute of UniverseAccess and the roles (A.11). Hand-written: EF has no model for any of it.
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(RowLevelSecuritySql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(RowLevelSecuritySql.Down());
    }
}
