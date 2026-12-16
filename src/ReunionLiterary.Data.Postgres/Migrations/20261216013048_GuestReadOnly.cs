using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261216013048_GuestReadOnly : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Hand-written: EF has no model for functions. The guest stays read-only (see GuestReadOnlySql).
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(GuestReadOnlySql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(GuestReadOnlySql.Down());
    }
}
