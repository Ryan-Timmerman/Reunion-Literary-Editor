using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261216010344_GlobalVisibility : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Hand-written: EF has no model for functions or policies. Global visibility (see GlobalVisibilitySql).
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(GlobalVisibilitySql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(GlobalVisibilitySql.Down());
    }
}
