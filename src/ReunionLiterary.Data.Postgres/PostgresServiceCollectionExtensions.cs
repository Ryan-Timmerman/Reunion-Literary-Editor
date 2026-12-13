using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ReunionLiterary.Data.Postgres;

public static class PostgresServiceCollectionExtensions
{
    /// <summary>The data services on a PostgreSQL database (the web server).</summary>
    public static IServiceCollection AddReunionPostgres(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextFactory<PostgresReunionDbContext>(o => o.UseNpgsql(connectionString));
        services.AddReunionContextFactory<PostgresReunionDbContext>();
        return services.AddReunionData();
    }
}
