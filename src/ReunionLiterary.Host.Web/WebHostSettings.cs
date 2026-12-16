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

    /// <summary>
    /// Believe the <c>X-Forwarded-For</c> / <c>X-Forwarded-Proto</c> headers of a reverse proxy in front of the server (a
    /// homelab's Caddy, nginx or Traefik), so sign-in cookies and links know the page was reached over HTTPS. Turn on only
    /// when every request really comes through such a proxy, because any client could otherwise claim to be anyone.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; }

    /// <summary>
    /// Where the keys that sign the sign-in cookies are kept, so a restart doesn't sign everyone out. Back this folder up with the
    /// database; anyone who can read it can forge a sign-in. Empty means a <c>keys</c> folder next to the development database.
    /// </summary>
    public string? DataProtectionKeysPath { get; set; }

    /// <summary>A label shown on every page so a test server is obvious at a glance (F-05.6); empty for none.</summary>
    public string? InstanceLabel { get; set; }

    /// <summary>The label's color, as a CSS color such as <c>#c62828</c>.</summary>
    public string? InstanceColor { get; set; }

    /// <summary>The largest <c>.trw3</c> file the import accepts (W-07.8).</summary>
    public long MaxImportBytes { get; set; } = 512L * 1024 * 1024;

    /// <summary>Where a Linux server install keeps its settings (the install script creates it).</summary>
    public const string ServerConfigPath = "/etc/reunion/appsettings.json";

    /// <summary>The service user's data folder on a Linux server install; used for the keys when it exists.</summary>
    public const string ServerDataFolder = "/var/lib/reunion";

    /// <summary>The folder for the cookie-signing keys when none is configured.</summary>
    public static string DefaultKeysPath() =>
        OperatingSystem.IsLinux() && Directory.Exists(ServerDataFolder)
            ? Path.Combine(ServerDataFolder, "keys")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReunionLiterary", "keys");

    /// <summary>The development SQLite file, in the user's local application data.</summary>
    public static string DefaultSqlitePath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReunionLiterary", "web-dev.db");
}

/// <summary>The web host's log messages.</summary>
internal static partial class HostLog
{
    [LoggerMessage(Level = LogLevel.Critical,
        Message = "The development database (SQLite) has no sign-in, so it only listens on this computer. Stopping: it was asked to listen on {Addresses}. Use PostgreSQL for a server.")]
    public static partial void NotLoopback(ILogger logger, string addresses);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "FIRST-RUN SETUP: this server has no accounts yet. Open /setup and enter the setup token {Token} to make the first administrator. The token is shown only in this log and stops working once an administrator exists or the server restarts.")]
    public static partial void SetupToken(ILogger logger, string token);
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
