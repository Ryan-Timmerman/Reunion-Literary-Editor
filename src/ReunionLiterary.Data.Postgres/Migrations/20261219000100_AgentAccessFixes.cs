using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261219000100_AgentAccessFixes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Hand-written: EF has no model for functions, triggers or these checks (see AgentAccessFixesSql). The model is unchanged.
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(AgentAccessFixesSql.Up());
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        ArgumentNullException.ThrowIfNull(migrationBuilder);
        migrationBuilder.Sql(AgentAccessFixesSql.Down());
    }
}
