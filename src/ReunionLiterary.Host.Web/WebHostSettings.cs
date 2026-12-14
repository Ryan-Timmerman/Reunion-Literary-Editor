using System.Net;

namespace ReunionLiterary.Host.Web;

/// <summary>Which database the web host uses.</summary>
public enum DatabaseProvider
{
    /// <summary>A SQLite file: for development only.</summary>
    Sqlite,

    /// <summary>PostgreSQL: what a real server uses (A.1).</summary>
    Postgres,
}

/// <summary>The <c>Reunion</c> section of the configuration (appsettings.json or environment variables, <c>Reunion__Database</c>).</summary>
public sealed class WebHostSettings
{
    public const string Section = "Reunion";

    public DatabaseProvider Database { get; set; } = DatabaseProvider.Sqlite;

    /// <summary>The temporary development user's ID, until Phase 6 adds accounts.</summary>
    public Guid DevUserId { get; set; } = new("0193f0a0-0000-7000-8000-00000000d001");

    public string DevUserName { get; set; } = "Developer";

    /// <summary>The largest <c>.trw3</c> file the import accepts (W-07.8).</summary>
    public long MaxImportBytes { get; set; } = 512L * 1024 * 1024;

    /// <summary>The development SQLite file, in the user's local application data.</summary>
    public static string DefaultSqlitePath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReunionLiterary", "web-dev.db");
}

/// <summary>The web host's log messages.</summary>
internal static partial class HostLog
{
    [LoggerMessage(Level = LogLevel.Critical,
        Message = "This server has no sign-in yet (Phase 6), so it only listens on this computer. Stopping: it was asked to listen on {Addresses}.")]
    public static partial void NotLoopback(ILogger logger, string addresses);
}

/// <summary>Whether a server address reaches only this computer.</summary>
public static class LoopbackCheck
{
    /// <summary>
    /// Whether a request may be served while the server has no sign-in (until Phase 6): it must come from this
    /// computer and name this computer in its <c>Host</c> header. The second check stops DNS rebinding, where a
    /// web page the user visits points its own name at 127.0.0.1 to reach this server.
    /// </summary>
    public static bool IsAllowed(IPAddress? remote, string? host)
    {
        if (remote is null || !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
        {
            return false;
        }

        return !string.IsNullOrEmpty(host) && IsLoopbackOnly("http://" + host);
    }

    /// <summary>
    /// True for <c>localhost</c>, <c>127.x.x.x</c> and <c>[::1]</c>; false for <c>0.0.0.0</c>, <c>[::]</c>,
    /// <c>*</c>, <c>+</c>, a host name or a network address.
    /// </summary>
    public static bool IsLoopbackOnly(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var hostStart = address.IndexOf("://", StringComparison.Ordinal);
        var rest = hostStart < 0 ? address : address[(hostStart + 3)..];
        var host = rest.StartsWith('[') ? rest[1..rest.IndexOf(']', StringComparison.Ordinal)] : rest.Split(':', '/')[0];
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
    }
}
