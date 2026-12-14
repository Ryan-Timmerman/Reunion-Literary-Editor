using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>Writes during imports (SQLite's one writer), upload folder safety and clean-up.</summary>
public sealed class WriteAndUploadTests
{
    [Fact]
    public async Task Writes_wait_for_an_import_on_a_single_writer_database_instead_of_freezing()
    {
        await using var app = await LocalApp.CreateAsync();
        var jobs = app.Get<ImportJobs>();
        var writes = app.Get<UiWrites>();
        var job = jobs.Track(app.Get<ICurrentUser>().UserId, "big.trw3", "Big");

        var ran = false;
        Assert.True(writes.Paused);
        Assert.Equal(UiWrites.PausedMessage, await writes.RunAsync(() => { ran = true; return Task.CompletedTask; }));
        Assert.False(ran);
        Assert.False(await writes.TrySetPreferenceAsync(PreferenceKeys.LastUniverseId, "x")); // skipped, no error

        jobs.Finish(job, ImportState.Succeeded);
        Assert.False(writes.Paused);
        Assert.Null(await writes.RunAsync(() => { ran = true; return Task.CompletedTask; }));
        Assert.True(ran);
    }

    [Fact]
    public async Task A_database_locked_by_another_program_gives_a_message_not_a_crash()
    {
        await using var app = await LocalApp.CreateAsync();
        var (universe, types) = await app.CreateClassicAsync();

        // As `reunion import` would: another connection holds the write lock.
        await using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = app.DatabasePath, Pooling = false }.ToString());
        await other.OpenAsync(TestContext.Current.CancellationToken);
        await using (var begin = other.CreateCommand())
        {
            begin.CommandText = "BEGIN IMMEDIATE";
            await begin.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        var writes = app.Get<UiWrites>();
        var watch = Stopwatch.StartNew();
        Assert.Equal(UiWrites.BusyMessage, await writes.RunAsync(() => app.Get<NodeService>().CreateAsync(universe.RootNodeId, types["person"])));
        Assert.False(await writes.TrySetPreferenceAsync(PreferenceKeys.LastUniverseId, universe.Id.ToString("D")));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"Took {watch.Elapsed}: the local app waits at most 5 s per write.");

        // Reads still work meanwhile.
        Assert.Single(await app.Get<UniverseService>().ListAsync());
    }

    [Fact]
    public async Task An_import_only_takes_files_from_an_upload_folder_it_may_delete()
    {
        await using var app = await LocalApp.CreateAsync();
        var folder = LocalApp.NewFolder(); // a user's folder, say
        try
        {
            var file = Path.Combine(folder, "My Novel.trw3");
            await File.WriteAllTextAsync(file, "not really", TestContext.Current.CancellationToken);

            Assert.Throws<ArgumentException>(() => app.Get<ImportJobs>().Start(app.Get<ICurrentUser>(), file, "My Novel.trw3", "Novel", null));
            ImportJobs.DeleteFolder(folder);
            Assert.True(File.Exists(file));
        }
        finally
        {
            LocalApp.DeleteFolder(folder);
        }
    }

    [Fact]
    public void Only_upload_folders_directly_in_the_temp_folder_count()
    {
        var upload = ImportJobs.NewUploadFolder();
        try
        {
            Assert.True(ImportJobs.IsUploadFolder(upload));
            Assert.True(ImportJobs.IsUploadFolder(upload + Path.DirectorySeparatorChar));
            Assert.False(ImportJobs.IsUploadFolder(Path.GetTempPath()));
            Assert.False(ImportJobs.IsUploadFolder(Path.Combine(upload, ImportJobs.UploadFolderPrefix + "nested")));
            Assert.False(ImportJobs.IsUploadFolder(Path.Combine(Path.GetTempPath(), "something-else")));
            Assert.False(ImportJobs.IsUploadFolder(null));
        }
        finally
        {
            ImportJobs.DeleteFolder(upload);
        }

        Assert.False(Directory.Exists(upload));
    }

    [Fact]
    public void Stale_upload_folders_are_swept_and_fresh_ones_kept()
    {
        var stale = ImportJobs.NewUploadFolder();
        var fresh = ImportJobs.NewUploadFolder();
        File.WriteAllText(Path.Combine(stale, "upload.trw3"), "left behind");
        var now = DateTime.UtcNow.AddMinutes(1);
        Directory.SetLastWriteTimeUtc(stale, now.AddDays(-2));
        try
        {
            ImportJobs.SweepStaleUploads(TimeSpan.FromDays(1), now);

            Assert.False(Directory.Exists(stale));
            Assert.True(Directory.Exists(fresh));
        }
        finally
        {
            ImportJobs.DeleteFolder(stale);
            ImportJobs.DeleteFolder(fresh);
        }
    }
}
