using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ReunionLiterary.Data.Sqlite;

/// <summary>
/// Used only by the EF tools (`dotnet ef migrations add`). Adding a migration doesn't connect,
/// so the connection string is a placeholder.
/// </summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<SqliteReunionDbContext>
{
    public SqliteReunionDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SqliteReunionDbContext>();
        options.UseSqlite("Data Source=design-time.db");
        return new SqliteReunionDbContext(options.Options);
    }
}
