using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Postgres;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Host.Web;
using ReunionLiterary.Host.Web.Components;
using ReunionLiterary.Host.Web.Components.Account;
using ReunionLiterary.Server;
using ReunionLiterary.Server.Accounts;
using ReunionLiterary.UI;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;

// The content root is the app's own folder, not the current directory, so appsettings.json (and its
// AllowedHosts) is read wherever the server is started from.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });

// A server install keeps its settings in a fixed place (self-hosting requirements). Order, last wins: the app's appsettings.json,
// /etc/reunion/appsettings.json, environment variables, command line. Absent on a development machine, so nothing changes there.
if (OperatingSystem.IsLinux())
{
    builder.Configuration.AddJsonFile(WebHostSettings.ServerConfigPath, optional: true, reloadOnChange: false);
    builder.Configuration.AddEnvironmentVariables();
    builder.Configuration.AddCommandLine(args);
}

var settings = builder.Configuration.GetSection(WebHostSettings.Section).Get<WebHostSettings>() ?? new WebHostSettings();

// PostgreSQL is the real server: accounts, sharing and row-level security (Phase 6). SQLite is for development only (A.1, R-14):
// one development user, no sign-in, this computer only.
var serverMode = settings.Database == DatabaseProvider.Postgres;
var connectionString = builder.Configuration.GetConnectionString("Reunion");
if (serverMode)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Set ConnectionStrings:Reunion to the PostgreSQL connection string.");
    }

    builder.Services.AddReunionPostgres(connectionString, enforceRowSecurity: true);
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

// Documents open in a new browser tab (F-42).
builder.Services.AddScoped<IDocumentOpener, NewTabDocumentOpener>();
builder.Services.AddScoped<IFileSaver, BrowserFileSaver>(); // exports are browser downloads (F-17, F-46)
builder.Services.AddSingleton(InstanceInfo.ForThisBuild(settings.InstanceLabel, settings.InstanceColor));
builder.Services.AddSingleton(new AdditionalRouteAssemblies([typeof(ReunionLiterary.Host.Web.Components.App).Assembly]));
var devUser = new FixedCurrentUser(settings.DevUserId, isServerAdmin: true);
if (serverMode)
{
    var keysPath = string.IsNullOrWhiteSpace(settings.DataProtectionKeysPath) ? WebHostSettings.DefaultKeysPath() : settings.DataProtectionKeysPath;
    Directory.CreateDirectory(keysPath);
    builder.Services.AddDataProtection().SetApplicationName("ReunionLiterary").PersistKeysToFileSystem(new DirectoryInfo(keysPath));
    builder.Services.AddReunionServerAccess();
    builder.Services.AddReunionAccounts(connectionString!);
    builder.Services.AddScoped<IHostAccount, WebHostAccount>();
    builder.Services.AddReunionUi(sp => sp.GetRequiredService<WebCurrentUser>());
    builder.Services.AddCascadingAuthenticationState();

    // Fail closed: anything without its own rule needs a signed-in account. The sign-in pages say [AllowAnonymous].
    builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
    if (settings.TrustForwardedHeaders)
    {
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });
    }
}
else
{
    builder.Services.AddReunionUi(_ => devUser);
}

builder.Services.AddSingleton(new ImportOptions
{
    MaxFileBytes = settings.MaxImportBytes,

    // SQLite has one writer: an import's transaction would block every other write until it ends.
    PauseWritesDuringImports = !serverMode,
});
builder.Services.AddSingleton(new StartupStep(async (sp, ct) =>
{
    // Migrations and the built-in templates on every start (self-hosting requirements).
    await sp.GetRequiredService<DatabaseInitializer>().InitializeAsync(ct);
    if (serverMode)
    {
        await PostgresRowSecurity.VerifyEnforcedAsync(sp.GetRequiredService<IDbContextFactory<ReunionDbContext>>(), ct);
        await sp.MigrateAccountsAsync(ct);
        await sp.GetRequiredService<GuestAccessService>().EnsureAsync(ct);
    }
    else
    {
        await sp.GetRequiredService<UserService>().EnsureAsync(devUser.UserId, settings.DevUserName, ct);
    }
}));

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()

    // The rich-text editor sends the whole document on each change; SignalR's 32 KB default drops the
    // connection for longer documents (Phase 0). Phase 5 caps document size to match.
    .AddHubOptions(o => o.MaximumReceiveMessageSize = 2 * 1024 * 1024);

// Health (self-hosting requirements): "live" means the process answers. "ready" also means the database connects; migrations have
// already run because startup finishes before the server listens (AppStartup, below).
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);

var app = builder.Build();

if (serverMode)
{
    if (settings.TrustForwardedHeaders)
    {
        app.UseForwardedHeaders();
    }

    app.UseAuthentication();

    // A visitor who hasn't signed in acts as the built-in guest while an administrator allows Global universes (W-03.5); the guest
    // reads only what the Global grants give it. The sign-in pages see nobody, so signing in works as before. Blazor starts a
    // circuit with this request's user, so the circuit is the guest too.
    PathString[] accountPaths = ["/login", "/setup", "/invite", "/reset", "/logout"];
    app.Use(async (context, next) =>
    {
        if (context.User.Identity?.IsAuthenticated != true
            && !accountPaths.Any(p => context.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
            && await context.RequestServices.GetRequiredService<GuestAccessService>().IsOpenAsync(context.RequestAborted))
        {
            context.User = GuestPrincipal.Create();
        }

        await next(context);
    });
    app.UseAuthorization();
}
else
{
    // The development database has no sign-in, so serve only this computer, from the first request: the remote address must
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
}

app.UseAntiforgery();
app.MapStaticAssets().AllowAnonymous(); // the sign-in pages' styles and script; nothing in them is private
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(Routes).Assembly);

// Anonymous and free of data: a service manager or install script polls these (Phase 10.1).
app.MapHealthChecks("/healthz", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/healthz/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }).AllowAnonymous();

if (serverMode)
{
    // Sign out. A POST, so a link or an image on another site can't do it; the cookie is SameSite=Lax, which a cross-site POST
    // doesn't carry, so no antiforgery token is needed (the page that posts is interactive and has none to give).
    app.MapPost("/logout", async (SignInManager<ReunionIdentityUser> signIn) =>
    {
        await signIn.SignOutAsync();
        return Results.LocalRedirect("/login");
    }).AllowAnonymous().DisableAntiforgery();
}
else
{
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
}

await app.Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
if (serverMode)
{
    // No account yet: the first administrator proves they installed the server with a token only the log shows (W-02.1).
    await using var scope = app.Services.CreateAsyncScope();
    if (await scope.ServiceProvider.GetRequiredService<AccountService>().NeedsSetupAsync())
    {
        HostLog.SetupToken(app.Logger, app.Services.GetRequiredService<SetupToken>().Create());
    }
}

await app.RunAsync();
