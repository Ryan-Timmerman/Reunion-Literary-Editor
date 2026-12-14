using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Html;
using ReunionLiterary.Importer;
using ReunionLiterary.Importer.Tests.Infrastructure;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The UI's services: local app startup, background imports (W-07), and the host wiring.</summary>
public sealed class ServiceTests
{
    [Fact]
    public async Task A_local_app_creates_its_user_once_and_keeps_it_across_restarts_F111_6()
    {
        var folder = LocalApp.NewFolder();
        try
        {
            Guid first;
            await using (var app = await LocalApp.CreateAsync(folder, ownsFolder: false))
            {
                var user = app.Get<ICurrentUser>();
                first = user.UserId;
                Assert.True(user.IsServerAdmin);
                await app.CreateClassicAsync();
            }

            await using var restarted = await LocalApp.CreateAsync(folder, ownsFolder: false);
            Assert.Equal(first, restarted.Get<ICurrentUser>().UserId);
            Assert.Single(await restarted.Get<UniverseService>().ListAsync());
        }
        finally
        {
            LocalApp.DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task Hosts_get_the_real_html_pipeline_F41_3()
    {
        await using var app = await LocalApp.CreateAsync();
        Assert.IsType<DocumentHtmlCleaner>(app.Get<IHtmlCleaner>());
    }

    [Fact]
    public async Task An_import_runs_in_the_background_and_deletes_its_upload_W07_8()
    {
        await using var app = await LocalApp.CreateAsync();
        var (uploaded, folder) = Upload(fixture =>
        {
            fixture.Series(1, "The Series", at: 0);
            fixture.Book(1, 1, "Book One", at: 1);
        });

        var jobs = app.Get<ImportJobs>();
        var job = jobs.Start(app.Get<ICurrentUser>(), uploaded, "Fixture Universe.trw3", "Imported", password: null);
        await WaitAsync(job);

        Assert.Equal(ImportState.Succeeded, job.State);
        Assert.True(job.Report!.Passed);
        Assert.Equal("Imported", job.Report.UniverseName);
        Assert.Contains(await app.Get<UniverseService>().ListAsync(), u => u.Id == job.Report.UniverseId);
        Assert.False(Directory.Exists(folder));
        Assert.Same(job, Assert.Single(jobs.For(app.Get<ICurrentUser>().UserId)));
        Assert.Empty(jobs.For(Guid.CreateVersion7())); // another user's list
    }

    [Fact]
    public async Task An_encrypted_file_needs_its_password_W07_4()
    {
        await using var app = await LocalApp.CreateAsync();
        var (uploaded, _) = Upload(fixture => fixture.Series(1, "Secret", at: 0), password: "hunter2");
        Assert.True(Trw3Importer.NeedsPassword(uploaded));

        var job = app.Get<ImportJobs>().Start(app.Get<ICurrentUser>(), uploaded, "secret.trw3", "Secret", password: "wrong");
        await WaitAsync(job);

        Assert.Equal(ImportState.Failed, job.State);
        Assert.Contains("password", job.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await app.Get<UniverseService>().ListAsync());
    }

    [Fact]
    public void A_plain_file_needs_no_password()
    {
        var (uploaded, folder) = Upload(fixture => fixture.Series(1, "Open", at: 0));
        try
        {
            Assert.False(Trw3Importer.NeedsPassword(uploaded));
        }
        finally
        {
            ImportJobs.DeleteFolder(folder);
        }
    }

    [Fact]
    public async Task A_background_job_runs_as_the_user_who_started_it_A11()
    {
        await using var app = await LocalApp.CreateAsync();
        var requester = new FixedCurrentUser(Guid.CreateVersion7(), isServerAdmin: true);
        await app.Get<UserService>().EnsureAsync(requester.UserId, "Requester");
        var (uploaded, _) = Upload(fixture => fixture.Series(1, "Theirs", at: 0));

        var job = app.Get<ImportJobs>().Start(requester, uploaded, "theirs.trw3", "Theirs", password: null);
        await WaitAsync(job);

        var universe = await app.Get<UniverseService>().GetAsync(job.Report!.UniverseId);
        Assert.Equal(requester.UserId, universe.OwnerUserId);
    }

    [Fact]
    public async Task Only_a_server_administrator_can_start_an_import_W07()
    {
        await using var app = await LocalApp.CreateAsync();
        var member = new FixedCurrentUser(Guid.CreateVersion7(), isServerAdmin: false);
        var (uploaded, folder) = Upload(fixture => fixture.Series(1, "Theirs", at: 0));
        try
        {
            var jobs = app.Get<ImportJobs>();
            Assert.Throws<UniverseAccessDeniedException>(() => jobs.Start(member, uploaded, "theirs.trw3", "Theirs", password: null));
            Assert.Empty(jobs.For(member.UserId));
            Assert.True(File.Exists(uploaded)); // refused before the job could take (and delete) the upload
            Assert.Empty(await app.Get<UniverseService>().ListAsync());
        }
        finally
        {
            ImportJobs.DeleteFolder(folder);
        }
    }

    /// <summary>A legacy file copied into an upload folder of its own, as the import panel does.</summary>
    private static (string Path, string Folder) Upload(Action<LegacyFixture> build, string? password = null)
    {
        using var fixture = new LegacyFixture(password);
        build(fixture);
        var source = fixture.Close();
        var folder = ImportJobs.NewUploadFolder();
        var path = Path.Combine(folder, "upload.trw3");
        File.Copy(source, path);
        return (path, folder);
    }

    private static async Task WaitAsync(ImportJob job)
    {
        for (var i = 0; i < 600 && job.State == ImportState.Running; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.NotEqual(ImportState.Running, job.State);
    }
}
