using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Html;

namespace ReunionLiterary.Importer.Tests.Infrastructure;

/// <summary>A fresh SQLite database with the services wired as the CLI wires them (the real HTML cleaner included).</summary>
public sealed class ImportHarness : IAsyncDisposable
{
    private readonly string _folder;
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    private ImportHarness(string folder, ServiceProvider provider, Guid userId)
    {
        _folder = folder;
        _provider = provider;
        _scope = provider.CreateAsyncScope();
        UserId = userId;
    }

    public Guid UserId { get; }

    public Trw3Importer Importer => Get<Trw3Importer>();
    public UniverseService Universes => Get<UniverseService>();
    public SnapshotService Snapshots => Get<SnapshotService>();
    public NodeService Nodes => Get<NodeService>();
    public DocumentService Documents => Get<DocumentService>();
    public ReferenceService References => Get<ReferenceService>();
    public SettingsService Settings => Get<SettingsService>();

    public static async Task<ImportHarness> CreateAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "reunion-import-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var userId = Guid.CreateVersion7();
        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUser>(new FixedCurrentUser(userId, isServerAdmin: true)); // importing is for administrators (W-07)
        services.AddSingleton<IHtmlCleaner, DocumentHtmlCleaner>();
        services.AddReunionSqlite(new SqliteConnectionStringBuilder { DataSource = Path.Combine(folder, "test.db"), Pooling = false }.ToString());
        services.AddReunionImporter();
        var harness = new ImportHarness(folder, services.BuildServiceProvider(), userId);
        await harness.Get<DatabaseInitializer>().InitializeAsync();
        await harness.Get<UserService>().EnsureAsync(harness.UserId, "Test User");
        return harness;
    }

    public T Get<T>()
        where T : notnull
        => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>Imports the fixture's file and returns the report and the universe's structure IDs.</summary>
    public async Task<ImportReport> ImportAsync(LegacyFixture fixture, string? password = null) =>
        await Importer.ImportAsync(fixture.Close(), password ?? fixture.Password);

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Leftovers in the temp folder are harmless.
        }
    }
}
