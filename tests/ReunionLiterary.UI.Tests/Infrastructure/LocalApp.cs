using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.UI.Tests.Infrastructure;

/// <summary>
/// The local app's services on a fresh SQLite file, wired exactly as the MAUI and Linux hosts wire them
/// (<see cref="ReunionUiServiceCollectionExtensions.AddReunionLocalApp"/>), with startup already run.
/// </summary>
public sealed class LocalApp : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    private readonly bool _ownsFolder;

    private LocalApp(string folder, ServiceProvider provider, bool ownsFolder)
    {
        Folder = folder;
        _provider = provider;
        _ownsFolder = ownsFolder;
        _scope = provider.CreateAsyncScope();
    }

    public string Folder { get; }

    public string DatabasePath => Path.Combine(Folder, "reunion.db");

    public IServiceProvider Services => _scope.ServiceProvider;

    public T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    public static Task<LocalApp> CreateAsync() => CreateAsync(NewFolder(), ownsFolder: true);

    /// <summary>
    /// The app on the database in <paramref name="folder"/>, which may already exist (a restart). With
    /// <paramref name="ownsFolder"/>, disposing the app deletes the folder; otherwise the caller does.
    /// </summary>
    public static async Task<LocalApp> CreateAsync(string folder, bool ownsFolder)
    {
        var services = new ServiceCollection();
        services.AddReunionLocalApp(Path.Combine(folder, "reunion.db"));
        var app = new LocalApp(folder, services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true }), ownsFolder);
        await app.Get<AppStartup>().EnsureStartedAsync();
        return app;
    }

    public static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "reunion-ui-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>A TRWEdit3 Classic universe, with node type IDs by system key.</summary>
    public async Task<(UniverseSummary Universe, IReadOnlyDictionary<string, Guid> Types)> CreateClassicAsync(string name = "Saga")
    {
        var universe = await Get<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, name);
        var structure = await Get<UniverseService>().GetStructureRowsAsync(universe.Id);
        return (universe, structure.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id));
    }

    public Task<UniverseModel> LoadAsync(Guid universeId) => Get<UniverseLoader>().LoadAsync(universeId);

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (_ownsFolder)
        {
            DeleteFolder(Folder);
        }
    }

    /// <summary>Deletes a test folder; a file still locked on Windows is left for the temp cleaner.</summary>
    public static void DeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
