using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;
using ReunionLiterary.Html;
using ReunionLiterary.Server.Accounts;
using ReunionLiterary.Server.Agents;

namespace ReunionLiterary.Server.Tests;

/// <summary>
/// The MCP endpoint end to end (W-14): a test server with the real token scheme, tools and data services under row-level security, called
/// through the SDK's own MCP client as an agent would.
/// </summary>
public sealed class McpEndpointTests(PostgresServer server) : IAsyncLifetime
{
    private const string Password = "correct horse battery";

    private TestDatabase? _database;
    private WebApplication? _app;
    private readonly ActingUser _person = new();
    private Guid _ownerId;
    private Guid _universeId;
    private Guid _rootId;

    private WebApplication App => _app ?? throw new InvalidOperationException("Not initialized.");

    public async ValueTask InitializeAsync()
    {
        _database = await server.AsAppRole.CreateDatabaseAsync();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var services = builder.Services;
        services.AddDataProtection();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(_person);
        services.AddScoped<ICurrentUser>(sp => (ICurrentUser?)AgentCurrentUser.FromRequest(sp) ?? sp.GetRequiredService<ActingUser>());
        services.AddSingleton<IHtmlCleaner, DocumentHtmlCleaner>();
        _database.AddTo(services);
        services.AddReunionServerAccess();
        services.AddReunionAccounts(_database.AdminConnectionString!);
        services.AddReunionAgents();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapReunionAgents();
        await _app.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        await _app.Services.MigrateAccountsAsync();
        await _app.StartAsync();

        // A person who administers the server and owns a universe that agents are allowed into.
        await using var scope = App.Services.CreateAsyncScope();
        var setup = await scope.ServiceProvider.GetRequiredService<AccountService>().SetupAsync(App.Services.GetRequiredService<SetupToken>().Create(), "owner", Password, "Owner");
        Assert.True(setup.Succeeded, string.Join(" ", setup.Errors));
        _ownerId = (await scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<ReunionIdentityUser>>().FindByNameAsync("owner"))!.Id;
        _person.Become(_ownerId, isAdmin: true);
        await scope.ServiceProvider.GetRequiredService<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        var universe = await scope.ServiceProvider.GetRequiredService<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        _universeId = universe.Id;
        _rootId = universe.RootNodeId;
        var agents = scope.ServiceProvider.GetRequiredService<AgentService>();
        await agents.RequestAsync(_universeId);
        await agents.ApproveAsync(_universeId);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    private async Task<T> AsPersonAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    private Task<string> NewTokenAsync(UniverseRole cap = UniverseRole.Editor) =>
        AsPersonAsync(async sp => (await sp.GetRequiredService<AgentService>().CreateTokenAsync("Test agent", cap, TimeSpan.FromDays(1))).Token);

    private async Task<McpClient> ConnectAsync(string token)
    {
        var http = App.GetTestServer().CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(http.BaseAddress!, AgentServiceCollectionExtensions.EndpointPath),
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
            },
            http,
            ownsHttpClient: true);
        return await McpClient.CreateAsync(transport);
    }

    private static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(tool, args);
        var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        Assert.False(result.IsError == true, $"{tool} failed: {text}");
        return JsonElement.Parse(text);
    }

    private static async Task<string> FailsAsync(McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(tool, args);
        Assert.True(result.IsError, $"{tool} should have failed.");
        return string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
    }

    [Fact]
    public async Task The_endpoint_refuses_requests_without_a_live_token_W_14_2()
    {
        using var http = App.GetTestServer().CreateClient();
        static StringContent Body() => new("{}", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync(AgentServiceCollectionExtensions.EndpointPath, Body())).StatusCode);

        using var bad = new HttpRequestMessage(HttpMethod.Post, AgentServiceCollectionExtensions.EndpointPath) { Content = Body() };
        bad.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "rla_not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(bad)).StatusCode);
    }

    [Fact]
    public async Task The_tools_are_the_editing_tools_and_nothing_that_needs_a_Manager_W_14_4()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var names = (await client.ListToolsAsync()).Select(t => t.Name).Order().ToList();
        Assert.Equal(
            ["create_item", "delete_item", "edit_item", "get_history", "get_item", "get_structure", "get_tree", "list_universes", "move_item",
             "read_document", "restore_document_version", "save_document", "search", "undelete_item"],
            names);
    }

    [Fact]
    public async Task An_agent_creates_an_item_and_writes_its_document_in_Markdown_W_14_5()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var universes = await CallAsync(client, "list_universes", []);
        Assert.Equal("Saga", universes[0].GetProperty("name").GetString());
        Assert.Equal("Editor", universes[0].GetProperty("role").GetString()); // its owner's agent, capped

        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = _universeId });
        var topicType = structure.GetProperty("itemTypes").EnumerateArray().First(t => t.GetProperty("name").GetString() == "Topic").GetProperty("id").GetGuid();
        var notesType = structure.GetProperty("itemTypes").EnumerateArray().First(t => t.GetProperty("hasDocument").GetBoolean()
            && t.GetProperty("name").GetString() == "Planning Document").GetProperty("id").GetGuid();

        var topic = await CallAsync(client, "create_item", new() { ["parentItemId"] = _rootId, ["typeId"] = topicType, ["name"] = "Dragons" });
        var notes = await CallAsync(client, "create_item", new() { ["parentItemId"] = topic.GetProperty("id").GetGuid(), ["typeId"] = notesType, ["name"] = "Dragon notes" });
        var notesId = notes.GetProperty("id").GetGuid();
        Assert.True(notes.GetProperty("changedByAgent").GetBoolean());

        var empty = await CallAsync(client, "read_document", new() { ["itemId"] = notesId });
        var saved = await CallAsync(client, "save_document", new()
        {
            ["itemId"] = notesId, ["expectedRevisionId"] = empty.GetProperty("revisionId").GetGuid(), ["content"] = "Dragons are **old**.",
        });
        Assert.Equal("Dragons are **old**.", saved.GetProperty("content").GetString());
        Assert.True(saved.GetProperty("savedByAgent").GetBoolean());

        var html = await AsPersonAsync(async sp => (await sp.GetRequiredService<DocumentService>().GetAsync(notesId))!);
        Assert.Contains("<strong>old</strong>", html.ContentHtml, StringComparison.Ordinal);
        Assert.NotNull(html.AgentTokenId);

        var stale = await FailsAsync(client, "save_document", new()
        {
            ["itemId"] = notesId, ["expectedRevisionId"] = empty.GetProperty("revisionId").GetGuid(), ["content"] = "Lost update",
        });
        Assert.Contains("changed", stale, StringComparison.OrdinalIgnoreCase);

        var found = await CallAsync(client, "search", new() { ["universeId"] = _universeId, ["text"] = "dragons" });
        Assert.Contains(found.GetProperty("hits").EnumerateArray(), h => h.GetProperty("itemId").GetGuid() == notesId);
    }

    [Fact]
    public async Task A_read_only_token_reads_but_cannot_write_W_14_4()
    {
        await using var client = await ConnectAsync(await NewTokenAsync(UniverseRole.Viewer));
        Assert.Equal("Viewer", (await CallAsync(client, "list_universes", []))[0].GetProperty("role").GetString());
        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = _universeId });
        var topicType = structure.GetProperty("itemTypes").EnumerateArray().First(t => t.GetProperty("name").GetString() == "Topic").GetProperty("id").GetGuid();
        await FailsAsync(client, "create_item", new() { ["parentItemId"] = _rootId, ["typeId"] = topicType, ["name"] = "Nope" });
    }

    [Fact]
    public async Task Writes_are_refused_while_the_universe_is_protected_and_everything_once_agents_are_turned_off_W_14_5()
    {
        var token = await NewTokenAsync();
        await using var client = await ConnectAsync(token);
        await AsPersonAsync(async sp =>
        {
            await sp.GetRequiredService<SettingsService>().SetSettingAsync(_universeId, UniverseSettingKeys.IsProtected, "true");
            return 0;
        });

        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = _universeId });
        var topicType = structure.GetProperty("itemTypes").EnumerateArray().First(t => t.GetProperty("name").GetString() == "Topic").GetProperty("id").GetGuid();
        Assert.Contains("protected", await FailsAsync(client, "create_item", new() { ["parentItemId"] = _rootId, ["typeId"] = topicType, ["name"] = "No" }), StringComparison.Ordinal);

        await AsPersonAsync(async sp =>
        {
            await sp.GetRequiredService<AgentService>().TurnOffAsync(_universeId);
            return 0;
        });
        Assert.Equal(0, (await CallAsync(client, "list_universes", [])).GetArrayLength());
        await FailsAsync(client, "get_structure", new() { ["universeId"] = _universeId });
    }

    [Fact]
    public async Task A_token_is_limited_to_its_calls_a_minute_W_14_8()
    {
        await AsPersonAsync(async sp =>
        {
            await sp.GetRequiredService<ServerSettingsService>().SetNumberAsync(ServerSettingKeys.AgentCallsPerMinute, 2);
            return 0;
        });

        await using var client = await ConnectAsync(await NewTokenAsync());
        var failures = 0;
        for (var i = 0; i < 4; i++)
        {
            var result = await client.CallToolAsync("list_universes", new Dictionary<string, object?>());
            failures += result.IsError == true ? 1 : 0;
        }

        Assert.True(failures >= 1, "The limit never applied."); // a minute boundary in the middle can let one more through
    }
}
