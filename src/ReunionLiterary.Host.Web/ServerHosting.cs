using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Console;

namespace ReunionLiterary.Host.Web;

/// <summary>What a server install needs around the app (self-hosting requirements): its settings file, journal logging and health.</summary>
public static class ServerHosting
{
    private const string Ready = "ready";

    /// <summary>
    /// Adds the install's settings file. Order, last wins: the app's appsettings.json, this file, environment variables, the command
    /// line. A missing file changes nothing.
    /// </summary>
    public static void AddServerConfigFile(this IConfigurationBuilder configuration, string path, string[] args)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.AddJsonFile(path, optional: true, reloadOnChange: false);

        // Added again so they still win over the file.
        configuration.AddEnvironmentVariables();
        configuration.AddCommandLine(args);
    }

    /// <summary>Under systemd (which sets <c>JOURNAL_STREAM</c>), one line per message with its priority, for <c>journalctl</c>.</summary>
    public static void UseJournalLogging(this ILoggingBuilder logging, bool underSystemd)
    {
        ArgumentNullException.ThrowIfNull(logging);
        if (underSystemd)
        {
            logging.ClearProviders();
            logging.AddSystemdConsole();
        }
    }

    public static void AddReunionHealth(this IServiceCollection services) =>
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [Ready]);

    /// <summary>
    /// <c>/healthz</c>: the process answers. <c>/healthz/ready</c>: the database does too (migrations have already run, because
    /// startup finishes before the server listens). Both are anonymous and say nothing but the status.
    /// </summary>
    public static void MapReunionHealth(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapHealthChecks("/healthz", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        endpoints.MapHealthChecks("/healthz/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(Ready) }).AllowAnonymous();
    }
}
