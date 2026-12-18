using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ReunionLiterary.Data.Sqlite;

public static class SqliteServiceCollectionExtensions
{
    /// <summary>The data services on a SQLite database (local apps), e.g. <c>Data Source=C:\…\reunion.db</c>.</summary>
    public static IServiceCollection AddReunionSqlite(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextFactory<SqliteReunionDbContext>(o => o.UseSqlite(connectionString));
        services.AddReunionContextFactory<SqliteReunionDbContext>();
        return services.AddReunionData().AddReunionUniverseFiles();
    }
}
