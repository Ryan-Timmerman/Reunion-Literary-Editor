using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ReunionLiterary.Data.Postgres;

public static class PostgresServiceCollectionExtensions
{
    /// <summary>The data services on a PostgreSQL database (the web server).</summary>
    /// <param name="services">The host's services.</param>
    /// <param name="connectionString">The connection string; the schema owner's, so migrations can run.</param>
    /// <param name="enforceRowSecurity">
    /// Drop to the restricted <c>reunion_app</c> role on every connection but a migration's, so row-level security applies (A.11).
    /// A server with accounts turns this on and calls <see cref="PostgresRowSecurity.VerifyEnforcedAsync"/> at startup.
    /// </param>
    public static IServiceCollection AddReunionPostgres(this IServiceCollection services, string connectionString, bool enforceRowSecurity = false)
    {
        services.AddDbContextFactory<PostgresReunionDbContext>(o => o.UseNpgsql(connectionString).AddInterceptors(new SessionIdentityInterceptor(enforceRowSecurity)));
        services.AddReunionContextFactory<PostgresReunionDbContext>();
        return services.AddReunionData();
    }
}
