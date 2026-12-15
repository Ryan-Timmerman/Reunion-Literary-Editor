using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Radzen;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Html;
using ReunionLiterary.Importer;
using ReunionLiterary.UI.Services;
using Toolbelt.Blazor.Extensions.DependencyInjection;

namespace ReunionLiterary.UI.Hosting;

/// <summary>What every host registers for the shared UI.</summary>
public static class ReunionUiServiceCollectionExtensions
{
    /// <summary>
    /// Adds the UI's services, Radzen, the document HTML pipeline (<see cref="DocumentHtmlCleaner"/> as the
    /// one <see cref="IHtmlCleaner"/>, F-41.3) and the importer. The host adds the database
    /// (<c>AddReunionSqlite</c> / <c>AddReunionPostgres</c>) and says who the user is.
    /// </summary>
    /// <param name="services">The host's services.</param>
    /// <param name="hostUser">The host's current user: the local user, or (until Phase 6) the web host's development user.</param>
    public static IServiceCollection AddReunionUi(this IServiceCollection services, Func<IServiceProvider, ICurrentUser> hostUser)
    {
        ArgumentNullException.ThrowIfNull(hostUser);
        services.AddRadzenComponents();
        services.AddHotKeys2();
        services.TryAddSingleton(new EditorTimings());
        services.TryAddSingleton<IHtmlCleaner, DocumentHtmlCleaner>();
        services.AddReunionImporter();

        // Inside a background job's scope the job's user, elsewhere the host's (A.11: jobs run as their requester).
        services.TryAddScoped<JobUser>();
        services.TryAddScoped<ICurrentUser>(sp => sp.GetRequiredService<JobUser>().User ?? hostUser(sp));
        services.TryAddScoped<IDocumentOpener, InPlaceDocumentOpener>(); // a host that opens documents differently registers its own first
        services.TryAddScoped<BrowserExports>();
        services.TryAddScoped<IFileSaver>(_ => new DownloadsFolderFileSaver()); // the web host saves through the browser instead
        services.TryAddScoped<IRichClipboard, BrowserClipboard>();

        services.TryAddSingleton<AppStartup>();
        services.TryAddSingleton<ImportJobs>();
        services.TryAddSingleton<PresenceService>();
        services.TryAddSingleton(new ImportOptions());
        services.TryAddScoped<UniverseLoader>();
        services.TryAddScoped<SessionState>();
        services.TryAddScoped<UiWrites>();
        services.TryAddSingleton(new DatabaseLocation("Database", "(not known)"));
        services.TryAddSingleton(InstanceInfo.ForThisBuild());
        services.TryAddScoped<IHostAccount, LocalHostAccount>(); // the web host with accounts registers its own first

        // Uploads left behind by an app that was closed or crashed mid-upload or mid-import (W-07.8).
        services.AddSingleton(new StartupStep((sp, _) =>
        {
            ImportJobs.SweepStaleUploads(TimeSpan.FromDays(1), sp.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);
            return Task.CompletedTask;
        }));
        return services;
    }

    /// <summary>
    /// The local apps (Windows, Android, Linux): one SQLite database at <paramref name="databasePath"/> and one
    /// local user, who administers it (F-111.6). The user is the database's first user, or a new one on first run.
    /// </summary>
    public static IServiceCollection AddReunionLocalApp(this IServiceCollection services, string databasePath, string userDisplayName = "Local user", string? defaultDatabasePath = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        // A write that finds the database locked (by `reunion import`, say) gives up after 5 seconds instead of
        // SQLite's 30, so the app's window doesn't sit frozen; the app's own imports pause writes instead.
        var connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, DefaultTimeout = 5 }.ToString();
        var localUser = new LocalCurrentUser();

        services.AddSingleton(localUser);
        services.TryAddSingleton<IAppRestarter, ProcessAppRestarter>();
        services.AddSingleton(sp => new LocalDatabase(defaultDatabasePath ?? databasePath, databasePath, sp.GetRequiredService<IAppRestarter>(), sp.GetService<IDatabaseFilePicker>()));
        services.TryAddSingleton<IDeviceTimeZone, OperatingSystemTimeZone>(); // the window is on this device; the web host asks the browser instead
        services.AddSingleton(DatabaseLocation.SqliteFile(databasePath));
        services.TryAddSingleton(new ImportOptions { PauseWritesDuringImports = true });
        services.AddReunionSqlite(connectionString);
        services.AddReunionUi(sp => sp.GetRequiredService<LocalCurrentUser>());
        services.AddSingleton(new StartupStep(async (sp, ct) =>
        {
            await sp.GetRequiredService<DatabaseInitializer>().InitializeAsync(ct).ConfigureAwait(false);
            var users = await LocalUsers.FindAsync(connectionString, ct).ConfigureAwait(false);
            localUser.Set(users.Count > 0 ? users[0] : Core.Time.Ids.New(sp.GetRequiredService<TimeProvider>()));
            await sp.GetRequiredService<UserService>().EnsureAsync(localUser.UserId, userDisplayName, ct).ConfigureAwait(false);
        }));
        return services;
    }
}

/// <summary>
/// The local apps' one user. Known only after startup has read the database, so it's set then; every page
/// waits for startup (<c>MainLayout</c>), so nothing reads it earlier. The local user administers their own
/// database (it may delete universes, A.4).
/// </summary>
public sealed class LocalCurrentUser : ICurrentUser
{
    private Guid? _userId;

    public Guid UserId => _userId ?? throw new InvalidOperationException("The local user isn't known until startup has run.");

    public bool IsServerAdmin => true;

    public IUserKeyRing KeyRing => EmptyUserKeyRing.Instance;

    internal void Set(Guid userId) => _userId = userId;
}
