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
public sealed partial class McpEndpointTests(PostgresServer server) : IAsyncLifetime
{
    private const string Password = "correct horse battery";

    private TestDatabase? _database;
    private WebApplication? _app;
    private readonly ActingUser _person = new();
    private readonly OpenDocuments _presence = new();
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
        services.AddSingleton<IDocumentPresence>(_presence);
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
            ["add_link", "create_item", "delete_item", "edit_item", "edit_link_period", "get_history", "get_item", "get_structure", "get_tree", "get_universe_design",
             "label_version", "list_deleted", "list_links", "list_universe_designs", "list_universes", "move_item", "read_document", "remove_link", "remove_version_label",
             "restore_document_version", "save_document", "save_universe_design", "search", "start_universe_design", "undelete_item"],
            names);
    }

    [Fact]
    public async Task An_agent_creates_an_item_and_writes_its_document_in_Markdown_W_14_5()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var universes = (await CallAsync(client, "list_universes", [])).GetProperty("universes");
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
    public async Task A_universe_ID_given_where_an_item_ID_is_wanted_means_its_root_item_W_14_13()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = _universeId });
        Assert.Equal(_rootId, structure.GetProperty("rootItemId").GetGuid());
        var topicType = structure.GetProperty("itemTypes").EnumerateArray().First(t => t.GetProperty("name").GetString() == "Topic").GetProperty("id").GetGuid();

        var topic = await CallAsync(client, "create_item", new() { ["parentItemId"] = _universeId, ["typeId"] = topicType, ["name"] = "Dragons" });
        Assert.Equal(_rootId, topic.GetProperty("parentId").GetGuid());

        var tree = await CallAsync(client, "get_tree", new() { ["itemId"] = _universeId });
        Assert.Equal(_rootId, tree.GetProperty("items")[0].GetProperty("id").GetGuid());
        Assert.Contains(tree.GetProperty("items").EnumerateArray(), i => i.GetProperty("name").GetString() == "Dragons");

        // The root keeps its protections: it can't be deleted, whichever ID names it.
        var root = await CallAsync(client, "get_item", new() { ["itemId"] = _universeId });
        Assert.Equal(_rootId, root.GetProperty("id").GetGuid());
        await FailsAsync(client, "delete_item", new() { ["itemId"] = _universeId, ["expectedRevisionId"] = root.GetProperty("revisionId").GetGuid() });
        Assert.False((await NodeAsync(_rootId)).IsDeleted);
    }

    [Fact]
    public async Task A_read_only_token_reads_but_cannot_write_W_14_4()
    {
        await using var client = await ConnectAsync(await NewTokenAsync(UniverseRole.Viewer));
        Assert.Equal("Viewer", (await CallAsync(client, "list_universes", [])).GetProperty("universes")[0].GetProperty("role").GetString());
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
        Assert.Equal(0, (await CallAsync(client, "list_universes", [])).GetProperty("universes").GetArrayLength());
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

    /// <summary>Documents a person has open for editing, as the web host's presence would report them.</summary>
    private sealed class OpenDocuments : IDocumentPresence
    {
        public HashSet<Guid> Open { get; } = [];

        public bool IsBeingEdited(Guid nodeId) => Open.Contains(nodeId);
    }

    /// <summary>The person adds a topic and a document under it (with <paramref name="html"/> saved, if any).</summary>
    private Task<(Guid Topic, Guid Document)> NewDocumentAsync(string html = "", Guid? universeId = null, Guid? rootId = null) => AsPersonAsync(async sp =>
    {
        var rows = await sp.GetRequiredService<UniverseService>().GetStructureRowsAsync(universeId ?? _universeId);
        Guid Type(string name) => rows.NodeTypes.First(t => t.Name == name).Id;
        var nodes = sp.GetRequiredService<NodeService>();
        var topic = await nodes.CreateAsync(rootId ?? _rootId, Type("Topic"), "Topic", NodePosition.Last);
        var document = await nodes.CreateAsync(topic.NodeId, Type("Planning Document"), "Notes", NodePosition.Last);
        if (html.Length > 0)
        {
            var documents = sp.GetRequiredService<DocumentService>();
            await documents.SaveAsync((await documents.GetAsync(document.NodeId))!.RevisionId, html);
        }

        return (topic.NodeId, document.NodeId);
    });

    private Task<DocumentSnapshot> StoredAsync(Guid documentId) => AsPersonAsync(async sp => (await sp.GetRequiredService<DocumentService>().GetAsync(documentId))!);

    private Task<NodeSnapshot> NodeAsync(Guid itemId) => AsPersonAsync(async sp => (await sp.GetRequiredService<SnapshotService>().GetNodeAsync(itemId))!);

    /// <summary>A second universe the person owns, approved for agents.</summary>
    private Task<(Guid Id, Guid Root)> NewApprovedUniverseAsync(string name) => AsPersonAsync(async sp =>
    {
        var universe = await sp.GetRequiredService<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, name);
        var agents = sp.GetRequiredService<AgentService>();
        await agents.RequestAsync(universe.Id);
        await agents.ApproveAsync(universe.Id);
        return (universe.Id, universe.RootNodeId);
    });

    private Task<int> ProtectAsync(Guid universeId) => AsPersonAsync(async sp =>
    {
        await sp.GetRequiredService<SettingsService>().SetSettingAsync(universeId, UniverseSettingKeys.IsProtected, "true");
        return 0;
    });

    private Task<int> SetNumberAsync(string key, int value) => AsPersonAsync(async sp =>
    {
        await sp.GetRequiredService<ServerSettingsService>().SetNumberAsync(key, value);
        return 0;
    });

    [Fact]
    public async Task A_document_read_and_saved_back_as_Markdown_is_unchanged_W_14_5()
    {
        var (_, documentId) = await NewDocumentAsync("<p>1984. A year</p><p>---</p><p># not a heading</p><p>H<sub>2</sub>O and <u>this</u></p><p>~~kept~~ &amp;amp;</p>");
        var before = await StoredAsync(documentId);
        await using var client = await ConnectAsync(await NewTokenAsync());

        var read = await CallAsync(client, "read_document", new() { ["itemId"] = documentId });
        await CallAsync(client, "save_document", new()
        {
            ["itemId"] = documentId, ["expectedRevisionId"] = read.GetProperty("revisionId").GetGuid(), ["content"] = read.GetProperty("content").GetString(),
        });

        var after = await StoredAsync(documentId);
        Assert.NotEqual(before.RevisionId, after.RevisionId);
        Assert.Equal(DocumentMarkdown.Canonical(before.ContentHtml), DocumentMarkdown.Canonical(after.ContentHtml));
    }

    [Fact]
    public async Task A_Markdown_save_is_refused_when_the_document_has_formatting_Markdown_cannot_hold_W_14_5()
    {
        var (_, documentId) = await NewDocumentAsync("<p style=\"text-align: center\">Centred</p><p><span style=\"color: red\">Red</span></p>");
        await using var client = await ConnectAsync(await NewTokenAsync());

        var read = await CallAsync(client, "read_document", new() { ["itemId"] = documentId });
        var revisionId = read.GetProperty("revisionId").GetGuid();
        var refused = await FailsAsync(client, "save_document", new() { ["itemId"] = documentId, ["expectedRevisionId"] = revisionId, ["content"] = "Centred" });
        Assert.Contains("\"html\"", refused, StringComparison.Ordinal);
        Assert.Equal(revisionId, (await StoredAsync(documentId)).RevisionId);

        var html = await CallAsync(client, "read_document", new() { ["itemId"] = documentId, ["format"] = "html" });
        await CallAsync(client, "save_document", new()
        {
            ["itemId"] = documentId, ["expectedRevisionId"] = revisionId, ["format"] = "html",
            ["content"] = html.GetProperty("content").GetString() + "<p>Added</p>",
        });
        Assert.Contains("text-align", (await StoredAsync(documentId)).ContentHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_agent_save_is_refused_while_its_user_has_unsaved_changes_and_keeps_them_W_14_5()
    {
        var (_, documentId) = await NewDocumentAsync("<p>Saved</p>");
        var saved = await StoredAsync(documentId);
        await AsPersonAsync(sp => sp.GetRequiredService<DocumentService>().AutoSaveAsync(saved.RevisionId, "<p>Typed but not saved</p>"));
        await using var client = await ConnectAsync(await NewTokenAsync());

        var refused = await FailsAsync(client, "save_document", new() { ["itemId"] = documentId, ["expectedRevisionId"] = saved.RevisionId, ["content"] = "Agent" });
        Assert.Contains("unsaved changes", refused, StringComparison.Ordinal);
        var draft = await AsPersonAsync(sp => sp.GetRequiredService<DocumentService>().GetAutoSaveAsync(documentId));
        Assert.Equal("<p>Typed but not saved</p>", draft?.ContentHtml);
        Assert.Equal(saved.RevisionId, (await StoredAsync(documentId)).RevisionId);
    }

    [Fact]
    public async Task A_revision_of_another_item_cannot_get_round_protection_F_05_W_14_5()
    {
        // The protected universe's document and item, and an unprotected universe whose item the agent names instead.
        var (protectedTopic, protectedDocument) = await NewDocumentAsync("<p>Protected text</p>");
        var other = await NewApprovedUniverseAsync("Open");
        var (otherTopic, otherDocument) = await NewDocumentAsync("<p>Other</p>", other.Id, other.Root);
        var document = await StoredAsync(protectedDocument);
        var topic = await NodeAsync(protectedTopic);
        await ProtectAsync(_universeId);
        await using var client = await ConnectAsync(await NewTokenAsync());

        await FailsAsync(client, "save_document", new() { ["itemId"] = otherDocument, ["expectedRevisionId"] = document.RevisionId, ["content"] = "Overwritten" });
        await FailsAsync(client, "save_document", new() { ["itemId"] = otherDocument, ["expectedRevisionId"] = document.RevisionId, ["content"] = "<p>Overwritten</p>", ["format"] = "html" });
        await FailsAsync(client, "restore_document_version", new() { ["itemId"] = otherDocument, ["revisionId"] = document.RevisionId, ["expectedRevisionId"] = document.RevisionId });
        await FailsAsync(client, "edit_item", new() { ["itemId"] = otherTopic, ["expectedRevisionId"] = topic.RevisionId, ["name"] = "Renamed" });
        await FailsAsync(client, "move_item", new() { ["itemId"] = otherTopic, ["expectedRevisionId"] = topic.RevisionId, ["newParentItemId"] = _rootId });
        await FailsAsync(client, "delete_item", new() { ["itemId"] = otherTopic, ["expectedRevisionId"] = topic.RevisionId });

        Assert.Equal(document.RevisionId, (await StoredAsync(protectedDocument)).RevisionId);
        Assert.Equal(topic.RevisionId, (await NodeAsync(protectedTopic)).RevisionId);
    }

    [Fact]
    public async Task Edit_item_never_changes_an_item_other_than_the_one_named_W_14_4()
    {
        var (first, _) = await NewDocumentAsync();
        var (second, _) = await NewDocumentAsync();
        await AsPersonAsync(async sp =>
        {
            var node = (await sp.GetRequiredService<SnapshotService>().GetNodeAsync(first))!;
            return await sp.GetRequiredService<NodeService>().EditAsync(node.RevisionId, new NodeEdit("First", "", node.Tag));
        });
        var secondNode = await NodeAsync(second);
        await using var client = await ConnectAsync(await NewTokenAsync());

        await FailsAsync(client, "edit_item", new() { ["itemId"] = first, ["expectedRevisionId"] = secondNode.RevisionId, ["description"] = "Changed" });

        Assert.Equal(secondNode.RevisionId, (await NodeAsync(second)).RevisionId);
        Assert.Equal("Topic", (await NodeAsync(second)).Name);
    }

    [Fact]
    public async Task An_open_document_cannot_be_saved_through_another_items_ID_W_14_5()
    {
        var (_, open) = await NewDocumentAsync("<p>Being edited</p>");
        var (_, closed) = await NewDocumentAsync("<p>Nobody here</p>");
        var revision = (await StoredAsync(open)).RevisionId;
        _presence.Open.Add(open);
        await using var client = await ConnectAsync(await NewTokenAsync());

        await FailsAsync(client, "save_document", new() { ["itemId"] = closed, ["expectedRevisionId"] = revision, ["content"] = "Overwritten" });
        await FailsAsync(client, "save_document", new() { ["itemId"] = open, ["expectedRevisionId"] = revision, ["content"] = "Overwritten" });

        Assert.Equal(revision, (await StoredAsync(open)).RevisionId);
    }

    [Fact]
    public async Task An_item_is_not_deleted_while_a_person_has_a_document_under_it_open_W_14_5()
    {
        var (topicId, documentId) = await NewDocumentAsync("<p>Being edited</p>");
        var topic = await NodeAsync(topicId);
        _presence.Open.Add(documentId);
        await using var client = await ConnectAsync(await NewTokenAsync());

        Assert.Contains("open", await FailsAsync(client, "delete_item", new() { ["itemId"] = topicId, ["expectedRevisionId"] = topic.RevisionId }), StringComparison.Ordinal);
        Assert.False((await NodeAsync(topicId)).IsDeleted);

        _presence.Open.Clear();
        Assert.True((await client.CallToolAsync("delete_item", new Dictionary<string, object?> { ["itemId"] = topicId, ["expectedRevisionId"] = topic.RevisionId })).IsError != true);
        Assert.True((await NodeAsync(topicId)).IsDeleted);
    }

    [Fact]
    public async Task History_lists_the_newest_changes_up_to_the_item_limit_W_14_8()
    {
        var (_, documentId) = await NewDocumentAsync("<p>One two</p>");
        await AsPersonAsync(async sp =>
        {
            var documents = sp.GetRequiredService<DocumentService>();
            return await documents.SaveAsync((await documents.GetAsync(documentId))!.RevisionId, "<p>One two three</p>");
        });
        await SetNumberAsync(ServerSettingKeys.AgentMaxItems, 2);
        await using var client = await ConnectAsync(await NewTokenAsync());

        var history = await CallAsync(client, "get_history", new() { ["itemId"] = documentId });
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal("document", history[0].GetProperty("kind").GetString());
        Assert.Equal(3, history[0].GetProperty("words").GetInt32());
    }

    [Fact]
    public async Task Universes_and_item_types_are_capped_at_the_item_limit_and_say_so_W_14_8()
    {
        await NewApprovedUniverseAsync("Second");
        await SetNumberAsync(ServerSettingKeys.AgentMaxItems, 1);
        await using var client = await ConnectAsync(await NewTokenAsync());

        var universes = await CallAsync(client, "list_universes", []);
        Assert.Equal(1, universes.GetProperty("universes").GetArrayLength());
        Assert.True(universes.GetProperty("truncated").GetBoolean());

        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = _universeId });
        Assert.Equal(1, structure.GetProperty("itemTypes").GetArrayLength());
        Assert.True(structure.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task A_time_without_an_offset_is_refused_rather_than_read_in_the_servers_zone_F_108()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var refused = await FailsAsync(client, "get_item", new() { ["itemId"] = _rootId, ["asOf"] = "2026-12-18T10:00:00" });
        Assert.Contains("offset", refused, StringComparison.Ordinal);

        var now = DateTime.UtcNow.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(_rootId, (await CallAsync(client, "get_item", new() { ["itemId"] = _rootId, ["asOf"] = now })).GetProperty("id").GetGuid());
        Assert.Equal(_rootId, (await CallAsync(client, "get_tree", new() { ["itemId"] = _rootId, ["asOf"] = DateTimeOffset.UtcNow.AddMinutes(1).ToOffset(TimeSpan.FromHours(-5)).ToString("o", System.Globalization.CultureInfo.InvariantCulture) }))
            .GetProperty("items")[0].GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Too_many_failed_sign_ins_from_one_address_are_refused_for_a_while_W_14_8()
    {
        var token = await NewTokenAsync();
        using var http = App.GetTestServer().CreateClient();
        async Task<HttpStatusCode> PostAsync(string bearer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, AgentServiceCollectionExtensions.EndpointPath)
            {
                Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
            return (await http.SendAsync(request)).StatusCode;
        }

        Assert.NotEqual(HttpStatusCode.Unauthorized, await PostAsync(token));
        for (var i = 0; i < AgentRateLimiter.FailedSignInsPerMinute; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync("rla_guess-" + i));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(token));
    }
}
