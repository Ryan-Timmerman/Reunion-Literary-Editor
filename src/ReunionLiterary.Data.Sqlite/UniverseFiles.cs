using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data.Sqlite;

/// <summary>Universe downloads are SQLite files (A.10), whichever database the universe is in.</summary>
public static class UniverseFileServiceCollectionExtensions
{
    /// <summary>Adds <see cref="UniverseFileService"/>. <c>AddReunionSqlite</c> does this itself; a PostgreSQL host calls it.</summary>
    public static IServiceCollection AddReunionUniverseFiles(this IServiceCollection services)
    {
        services.TryAddSingleton<IUniverseFileFactory, SqliteUniverseFileFactory>();
        services.TryAddScoped<UniverseFileService>();
        return services;
    }

    private sealed class SqliteUniverseFileFactory : IUniverseFileFactory
    {
        public ReunionDbContext Create(string path)
        {
            // No pooling, so disposing the context closes the file, and it can be read and deleted.
            var connection = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
            return new SqliteReunionDbContext(new DbContextOptionsBuilder<SqliteReunionDbContext>().UseSqlite(connection).Options);
        }
    }
}
