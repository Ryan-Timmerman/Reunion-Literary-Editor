using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ReunionLiterary.Data.Postgres;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
[DbContext(typeof(PostgresReunionDbContext))]
[Migration("20261216000000_StructureUsage")]
public partial class _20261216000000_StructureUsage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The structure editor's counts, readable by an administrator without access to the universe. Hand-written: EF has no model for functions.
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(RowLevelSecuritySql.StructureUsageUp());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(RowLevelSecuritySql.StructureUsageDown());
    }
}
