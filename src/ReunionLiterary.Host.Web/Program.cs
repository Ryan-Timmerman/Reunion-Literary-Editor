using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Postgres;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Host.Web;
using ReunionLiterary.Host.Web.Components;
using ReunionLiterary.UI;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;

// The content root is the app's own folder, not the current directory, so appsettings.json (and its
// AllowedHosts) is read wherever the server is started from.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
var settings = builder.Configuration.GetSection(WebHostSettings.Section).Get<WebHostSettings>() ?? new WebHostSettings();

// The database: PostgreSQL on a server; SQLite is allowed for development (A.1, R-14).
var connectionString = builder.Configuration.GetConnectionString("Reunion");
if (settings.Database == DatabaseProvider.Postgres)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Set ConnectionStrings:Reunion to the PostgreSQL connection string.");
    }

    builder.Services.AddReunionPostgres(connectionString);
    var postgres = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
    builder.Services.AddSingleton(new DatabaseLocation("PostgreSQL", $"{postgres.Database} on {postgres.Host}"));
}
else
{
    connectionString ??= new SqliteConnectionStringBuilder { DataSource = WebHostSettings.DefaultSqlitePath() }.ToString();
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(new SqliteConnectionStringBuilder(connectionString).DataSource))!);
    builder.Services.AddReunionSqlite(connectionString);
    builder.Services.AddSingleton(DatabaseLocation.SqliteFile(new SqliteConnectionStringBuilder(connectionString).DataSource));
}

// Until accounts arrive (Phase 6): one development user, who administers the server.
var devUser = new FixedCurrentUser(settings.DevUserId, isServerAdmin: true);
// Documents open in a new browser tab (F-42).
builder.Services.AddScoped<IDocumentOpener, NewTabDocumentOpener>();
builder.Services.AddReunionUi(_ => devUser);
builder.Services.AddSingleton(new ImportOptions
{
    MaxFileBytes = settings.MaxImportBytes,

    // SQLite has one writer: an import's transaction would block every other write until it ends.
    PauseWritesDuringImports = settings.Database == DatabaseProvider.Sqlite,
});
builder.Services.AddSingleton(new StartupStep(async (sp, ct) =>
{
    // Migrations and the built-in templates on every start (self-hosting requirements).
    await sp.GetRequiredService<DatabaseInitializer>().InitializeAsync(ct);
    await sp.GetRequiredService<UserService>().EnsureAsync(devUser.UserId, settings.DevUserName, ct);
}));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()

    // The rich-text editor sends the whole document on each change; SignalR's 32 KB default drops the
    // connection for longer documents (Phase 0). Phase 5 caps document size to match.
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 2 * 1024 * 1024);

var app = builder.Build();

// Until there's a sign-in (Phase 6), serve only this computer, from the first request: the remote address must
// be loopback and the Host header must name this computer (no DNS rebinding). This doesn't depend on
// configuration or on the startup check below, which runs only once the server is already listening.
app.Use(async (context, next) =>
{
    if (!LoopbackCheck.IsAllowed(context.Connection.RemoteIpAddress, context.Request.Host.Host))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    await next(context);
});

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(Routes).Assembly);

// And stop if it was asked to listen beyond this computer, or doesn't say where it listens (Phase 6 ordering
// note). The middleware above already refuses any request that arrives meanwhile.
app.Lifetime.ApplicationStarted.Register(() =>
{
    var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses;
    var exposed = addresses is null || addresses.Count == 0
        ? ["(unknown addresses)"]
        : addresses.Where(a => !LoopbackCheck.IsLoopbackOnly(a)).ToList();
    if (exposed.Count > 0)
    {
        HostLog.NotLoopback(app.Logger, string.Join(", ", exposed));
        app.Lifetime.StopApplication();
    }
});

await app.Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
await app.RunAsync();
