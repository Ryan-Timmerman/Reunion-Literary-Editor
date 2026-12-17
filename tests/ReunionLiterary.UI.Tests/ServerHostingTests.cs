using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Host.Web;

namespace ReunionLiterary.UI.Tests;

/// <summary>The server install's health endpoints and settings file (Phase 10).</summary>
public sealed class ServerHostingTests
{
    [Theory]
    [InlineData(true, HttpStatusCode.OK)]
    [InlineData(false, HttpStatusCode.ServiceUnavailable)]
    public async Task Health_is_anonymous_and_ready_means_the_database_answers(bool databaseThere, HttpStatusCode ready)
    {
        var folder = Directory.CreateTempSubdirectory("reunion-health-");
        try
        {
            // Read-only, so a missing file stays missing and can't be opened.
            var path = Path.Combine(folder.FullName, "health.db");
            if (databaseThere)
            {
                await File.WriteAllBytesAsync(path, [], TestContext.Current.CancellationToken);
            }

            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddReunionSqlite($"Data Source={path};Mode=ReadOnly;Pooling=False");
            builder.Services.AddReunionHealth();
            builder.Services.AddAuthentication().AddCookie();
            builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
            await using var app = builder.Build();
            app.UseAuthorization();
            app.MapReunionHealth();
            await app.StartAsync(TestContext.Current.CancellationToken);

            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
            using var live = await client.GetAsync(new Uri("healthz", UriKind.Relative), TestContext.Current.CancellationToken);
            using var answer = await client.GetAsync(new Uri("healthz/ready", UriKind.Relative), TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            Assert.Equal(ready, answer.StatusCode);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_settings_file_beats_the_apps_own_and_the_command_line_beats_the_file()
    {
        var folder = Directory.CreateTempSubdirectory("reunion-config-");
        try
        {
            var path = Path.Combine(folder.FullName, "appsettings.json");
            await File.WriteAllTextAsync(path, """{ "Reunion": { "InstanceLabel": "file", "InstanceColor": "file" } }""", TestContext.Current.CancellationToken);
            var configuration = new ConfigurationBuilder();
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Reunion:InstanceLabel"] = "app", ["Reunion:Database"] = "app" });

            configuration.AddServerConfigFile(path, ["--Reunion:InstanceColor=command line"]);
            var built = configuration.Build();

            Assert.Equal("file", built["Reunion:InstanceLabel"]);
            Assert.Equal("command line", built["Reunion:InstanceColor"]);
            Assert.Equal("app", built["Reunion:Database"]);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
