using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ReunionLiterary.Data;

namespace ReunionLiterary.Host.Web;

/// <summary>Whether the database answers. Reads no content, so the endpoint can be anonymous.</summary>
internal sealed class DatabaseHealthCheck(IDbContextFactory<ReunionDbContext> factory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("The database does not answer.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The message stays out of the anonymous response; the exception goes to the log.
            return HealthCheckResult.Unhealthy("The database check failed.", ex);
        }
    }
}
