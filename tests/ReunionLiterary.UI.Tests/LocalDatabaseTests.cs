using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>Choosing which SQLite file a local app opens (F-111.7).</summary>
public sealed class LocalDatabaseTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private readonly RecordingRestarter _restarter = new();
    private string DefaultPath => Path.Combine(_folder, "reunion.db");

    public LocalDatabaseTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IAppRestarter>(_restarter);
        Services.AddReunionLocalApp(DefaultPath);
    }

    public async ValueTask InitializeAsync() => await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private async Task<string> OtherDatabaseAsync()
    {
        var folder = Path.Combine(_folder, "other");
        await using var app = await LocalApp.CreateAsync(folder, ownsFolder: false);
        return Path.Combine(folder, "reunion.db");
    }

    [Fact]
    public void The_choice_is_resolved_from_the_command_line_then_the_environment_then_the_remembered_file_then_the_default_F111_7()
    {
        Assert.Equal(DefaultPath, DatabaseChoice.Resolve(DefaultPath, []));
        DatabaseChoice.Remember(DefaultPath, Path.Combine(_folder, "remembered.db"));
        Assert.Equal(Path.Combine(_folder, "remembered.db"), DatabaseChoice.Resolve(DefaultPath, []));
        Assert.Equal(Path.Combine(_folder, "flag.db"), DatabaseChoice.Resolve(DefaultPath, ["app.exe", "--db", Path.Combine(_folder, "flag.db")]));
        DatabaseChoice.Remember(DefaultPath, null);
        Assert.Equal(DefaultPath, DatabaseChoice.Resolve(DefaultPath, []));
    }

    [Fact]
    public async Task Open_remembers_an_existing_reunion_database_and_refuses_anything_else_F111_7()
    {
        var local = Services.GetRequiredService<LocalDatabase>();
        var other = await OtherDatabaseAsync();
        Assert.Null(local.Open(other));
        Assert.Equal(other, DatabaseChoice.Resolve(DefaultPath, []));

        Assert.Contains("already open", local.Open(DefaultPath), StringComparison.Ordinal);
        Assert.Contains("no file", local.Open(Path.Combine(_folder, "missing.db")), StringComparison.Ordinal);
        var junk = Path.Combine(_folder, "junk.db");
        await File.WriteAllTextAsync(junk, "this is not a database, just text that is long enough to be read as a header and fail");
        Assert.Contains("isn't a SQLite database", local.Open(junk), StringComparison.Ordinal);
        Assert.Equal(other, DatabaseChoice.Resolve(DefaultPath, [])); // refusals leave the choice alone

        local.UseDefault();
        Assert.Equal(DefaultPath, DatabaseChoice.Resolve(DefaultPath, []));
    }

    [Fact]
    public void Create_new_refuses_an_existing_file_and_makes_the_folder_F111_7()
    {
        var local = Services.GetRequiredService<LocalDatabase>();
        Assert.Contains("already there", local.CreateNew(DefaultPath), StringComparison.Ordinal);
        var fresh = Path.Combine(_folder, "new folder", "fresh.db");
        Assert.Null(local.CreateNew(fresh));
        Assert.Equal(fresh, DatabaseChoice.Resolve(DefaultPath, []));
    }

    [Fact]
    public async Task The_dashboard_panel_opens_the_file_and_restarts_F111_7()
    {
        var other = await OtherDatabaseAsync();
        var page = Render<DatabasePanel>();
        page.Find("input[name=databasePath]").Change(other);
        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Open", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Equal(1, _restarter.Count));
        Assert.Equal(other, DatabaseChoice.Resolve(DefaultPath, []));
    }

    [Fact]
    public void The_dashboard_panel_shows_why_a_file_was_refused_and_does_not_restart_F111_7()
    {
        var page = Render<DatabasePanel>();
        page.Find("input[name=databasePath]").Change(Path.Combine(_folder, "nope.db"));
        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Open", StringComparison.Ordinal)).Click();
        Assert.Contains("no file", page.Find("[role=alert]").TextContent, StringComparison.Ordinal);
        Assert.Equal(0, _restarter.Count);
    }

    private sealed class RecordingRestarter : IAppRestarter
    {
        public int Count { get; private set; }

        public void Restart() => Count++;
    }
}
