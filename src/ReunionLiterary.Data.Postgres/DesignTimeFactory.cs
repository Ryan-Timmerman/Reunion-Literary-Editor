using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// Used only by the EF tools (`dotnet ef migrations add`). Adding a migration doesn't connect,
/// so the connection string is a placeholder.
/// </summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<PostgresReunionDbContext>
{
    public PostgresReunionDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PostgresReunionDbContext>();
        options.UseNpgsql("Host=localhost;Database=reunion_design_time");
        return new PostgresReunionDbContext(options.Options);
    }
}
