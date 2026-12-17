using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Universe download (W-08, W-13.1, A.10): a SQLite file holding one universe and its history, and nothing else.</summary>
public abstract class UniverseFileTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : UniverseFileTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : UniverseFileTests(server);

    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionUniverseFiles();

    [Fact]
    public async Task The_file_holds_the_universe_with_its_history_and_no_other_A_10()
    {
        var u = await H.CreateClassicAsync("Mine");
        var other = await H.CreateClassicAsync("Other");
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Way of Kings");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "One");
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "A");
        var text = (await H.Snapshots.GetChildrenAsync(scene.NodeId)).Single();
        H.Tick();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(text.NodeId))!.RevisionId, "<p>Words in the file.</p>");

        await using var copy = await DownloadAsync(u.Id);
        await using var db = copy.Open();

        Assert.Equal(u.Id, (await db.Universes.SingleAsync()).Id);
        Assert.Equal(0, (await db.Universes.SingleAsync()).SearchIndexVersion);
        await using var source = await H.OpenDbAsync();
        source.SetSessionUser(H.UserId, false);
        Assert.Equal(await source.NodeRevisions.CountAsync(r => r.UniverseId == u.Id), await db.NodeRevisions.CountAsync());
        Assert.Equal(await source.DocumentRevisions.CountAsync(r => r.UniverseId == u.Id), await db.DocumentRevisions.CountAsync());
        Assert.Equal(0, await db.Nodes.CountAsync(n => n.UniverseId == other.Id));
        Assert.Empty(await db.Set<UniverseTemplate>().ToListAsync());
        Assert.Empty(await db.Set<DocumentAutoSave>().ToListAsync());
        Assert.Equal([H.UserId], await db.Users.Select(x => x.Id).ToListAsync());
    }

    [Fact]
    public async Task The_local_app_opens_the_file_and_finds_its_text_W_13_1()
    {
        var u = await H.CreateClassicAsync("Mine");
        var ann = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Annabel");

        await using var copy = await DownloadAsync(u.Id);
        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUser>(new FixedCurrentUser(H.UserId));
        services.AddSingleton<ReunionLiterary.Core.Text.IHtmlCleaner, ReunionLiterary.Core.Text.PassThroughHtmlCleaner>();
        services.AddReunionSqlite(copy.ConnectionString);
        await using var app = services.BuildServiceProvider();
        await using var scope = app.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DatabaseInitializer>().InitializeAsync();

        Assert.Equal(H.UserId, (await LocalUsers.FindAsync(copy.ConnectionString))[0]);
        Assert.Equal("Mine", (await scope.ServiceProvider.GetRequiredService<UniverseService>().ListAsync()).Single().Name);
        await using var db = copy.Open();
        Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS \"Value\" FROM \"SearchNames\" WHERE \"SearchNames\" MATCH 'annabel'").SingleAsync());
        Assert.NotEqual(Guid.Empty, ann.NodeId);
    }

    private async Task<Copy> DownloadAsync(Guid universeId)
    {
        var bytes = await H.Get<UniverseFileService>().CreateAsync(universeId);
        var path = Path.Combine(Path.GetTempPath(), $"reunion-download-test-{Guid.NewGuid():N}.db");
        await File.WriteAllBytesAsync(path, bytes);
        return new Copy(path);
    }

    private sealed class Copy(string path) : IAsyncDisposable
    {
        public string ConnectionString { get; } = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();

        public SqliteReunionDbContext Open() => new(new DbContextOptionsBuilder<SqliteReunionDbContext>().UseSqlite(ConnectionString).Options);

        public ValueTask DisposeAsync()
        {
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
            {
                File.Delete(file);
            }

            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Who may download (W-03.9), on the server as it runs: row-level security on.</summary>
public sealed class UniverseFileAccessTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess().AddReunionUniverseFiles();

    [Fact]
    public async Task Downloading_needs_Manager_W_03_9()
    {
        var u = await H.CreateClassicAsync();
        var editor = await H.NewUserAsync("Editor");
        var manager = await H.NewUserAsync("Manager");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, editor, UniverseRole.Editor);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, manager, UniverseRole.Manager);
        await using var asEditor = H.As(editor);
        await using var asManager = H.As(manager);

        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => asEditor.Get<UniverseFileService>().CreateAsync(u.Id));
        Assert.NotEmpty(await asManager.Get<UniverseFileService>().CreateAsync(u.Id));
    }
}
