using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReunionLiterary.Data.Postgres.Migrations;

/// <summary>
/// Hand-written (no model change): purge rebuilt after the Phase 11 review (W-14.7, <see cref="AgentAccessSql.UnwindFixesUp"/>).
/// </summary>
public partial class _20261219000200_AgentUnwindFixes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(AgentAccessSql.UnwindFixesUp());

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(AgentAccessSql.UnwindFixesDown());
}
