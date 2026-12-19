using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Tests;

/// <summary>The editing tools of W-14.11: dates, links, tags, version labels, the delete log and positions.</summary>
public sealed partial class McpEndpointTests
{
    private sealed record History(Guid Id, Guid Root, JsonElement Structure)
    {
        public Guid Type(string name) => Named("itemTypes", name).GetProperty("id").GetGuid();

        public JsonElement Named(string list, string name) =>
            Structure.GetProperty(list).EnumerateArray().First(t => t.GetProperty("name").GetString() == name);
    }

    /// <summary>A universe from the history template, which has dated types and timed link types.</summary>
    private async Task<History> NewHistoryAsync(ModelContextProtocol.Client.McpClient client)
    {
        var (id, root) = await AsPersonAsync(async sp =>
        {
            var universe = await sp.GetRequiredService<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.HistoryId, "Ages");
            var agents = sp.GetRequiredService<AgentService>();
            await agents.RequestAsync(universe.Id);
            await agents.ApproveAsync(universe.Id);
            return (universe.Id, universe.RootNodeId);
        });
        return new History(id, root, await CallAsync(client, "get_structure", new() { ["universeId"] = id }));
    }

    private static async Task<JsonElement> CreateAsync(
        ModelContextProtocol.Client.McpClient client, Guid parent, Guid type, string name, Dictionary<string, object?>? more = null)
    {
        var args = new Dictionary<string, object?>(more ?? []) { ["parentItemId"] = parent, ["typeId"] = type, ["name"] = name };
        return await CallAsync(client, "create_item", args);
    }

    private static Guid Id(JsonElement element, string property = "id") => element.GetProperty(property).GetGuid();

    private static string Text(JsonElement element, string property) => element.GetProperty(property).GetString()!;

    [Fact]
    public async Task An_agent_sets_reads_and_clears_dates_W_14_11()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var h = await NewHistoryAsync(client);
        Assert.Equal("period", Text(h.Named("itemTypes", "Event"), "dates"));
        Assert.Equal("none", Text(h.Named("itemTypes", "Place"), "dates"));

        var war = await CreateAsync(client, h.Root, h.Type("Event"), "War", new() { ["start"] = "1914-07-28", ["end"] = "1918", ["description"] = "Great" });
        Assert.Equal("1914-07-28", Text(war, "start"));
        Assert.Equal("1918", Text(war, "end"));
        Assert.Equal("Great", Text(war, "description"));

        var renamed = await CallAsync(client, "edit_item", new() { ["itemId"] = Id(war), ["expectedRevisionId"] = Id(war, "revisionId"), ["name"] = "Great War" });
        Assert.Equal("1914-07-28", Text(renamed, "start"));

        var cleared = await CallAsync(client, "edit_item", new() { ["itemId"] = Id(war), ["expectedRevisionId"] = Id(renamed, "revisionId"), ["end"] = "" });
        Assert.Equal("", Text(cleared, "end"));

        // A refused date creates nothing.
        var before = (await CallAsync(client, "get_tree", new() { ["itemId"] = h.Root })).GetProperty("items").GetArrayLength();
        await FailsAsync(client, "create_item", new() { ["parentItemId"] = h.Root, ["typeId"] = h.Type("Place"), ["name"] = "Ypres", ["start"] = "1914" });
        await FailsAsync(client, "create_item", new() { ["parentItemId"] = h.Root, ["typeId"] = h.Type("Event"), ["name"] = "Backwards", ["start"] = "1918", ["end"] = "1914" });
        await FailsAsync(client, "create_item", new() { ["parentItemId"] = h.Root, ["typeId"] = h.Type("Event"), ["name"] = "Vague", ["start"] = "long ago" });
        Assert.Equal(before, (await CallAsync(client, "get_tree", new() { ["itemId"] = h.Root })).GetProperty("items").GetArrayLength());

        // A description given at creation is searchable (A.8).
        var found = await CallAsync(client, "search", new() { ["universeId"] = h.Id, ["text"] = "Great" });
        Assert.Contains(found.GetProperty("hits").EnumerateArray(), x => Id(x, "itemId") == Id(war));
    }

    [Fact]
    public async Task An_agent_links_items_dates_the_link_and_removes_it_W_14_11()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var h = await NewHistoryAsync(client);
        var member = h.Named("linkTypes", "Member of");
        Assert.True(member.GetProperty("timed").GetBoolean());
        Assert.Equal(h.Type("Faction"), Id(member.GetProperty("rules")[0], "targetTypeId"));

        var person = Id(await CreateAsync(client, h.Root, h.Type("Person"), "Ada"));
        var faction = Id(await CreateAsync(client, h.Root, h.Type("Faction"), "Guild"));

        await FailsAsync(client, "add_link", new() { ["sourceItemId"] = faction, ["targetItemId"] = person, ["linkTypeId"] = Id(member) });
        var link = await CallAsync(client, "add_link", new() { ["sourceItemId"] = person, ["targetItemId"] = faction, ["linkTypeId"] = Id(member), ["start"] = "1840" });
        Assert.Equal("Guild", Text(link, "targetName"));

        var dated = await CallAsync(client, "edit_link_period", new() { ["itemId"] = faction, ["linkId"] = Id(link, "linkId"), ["start"] = "1840", ["end"] = "1850" });
        Assert.Equal("1850", Text(dated, "end"));

        var listed = (await CallAsync(client, "list_links", new() { ["itemId"] = faction })).GetProperty("links");
        Assert.Equal(Id(dated, "linkId"), Id(Assert.Single(listed.EnumerateArray()), "linkId"));

        // A link is only reached through one of its own ends.
        var other = Id(await CreateAsync(client, h.Root, h.Type("Person"), "Bel"));
        await FailsAsync(client, "remove_link", new() { ["itemId"] = other, ["linkId"] = Id(dated, "linkId") });
        await FailsAsync(client, "edit_link_period", new() { ["itemId"] = other, ["linkId"] = Id(dated, "linkId"), ["start"] = "1", ["end"] = "" });

        await CallAsTextAsync(client, "remove_link", new() { ["itemId"] = person, ["linkId"] = Id(dated, "linkId") });
        Assert.Equal(0, (await CallAsync(client, "list_links", new() { ["itemId"] = person })).GetProperty("links").GetArrayLength());
    }

    [Fact]
    public async Task An_agent_changes_part_of_a_tag_and_sees_the_palette_W_14_11()
    {
        var (topic, _) = await NewDocumentAsync();
        await using var client = await ConnectAsync(await NewTokenAsync());
        var item = await CallAsync(client, "get_item", new() { ["itemId"] = topic });
        Assert.Equal(10, item.GetProperty("palette").GetArrayLength());

        var tagged = await CallAsync(client, "edit_item", new()
        {
            ["itemId"] = topic, ["expectedRevisionId"] = Id(item, "revisionId"), ["tag"] = new Dictionary<string, object?> { ["shape"] = "diamond", ["fill"] = 3 },
        });
        var tag = tagged.GetProperty("tag");
        Assert.Equal("Diamond", Text(tag, "shape"));
        Assert.Equal(3, tag.GetProperty("fill").GetInt32());
        Assert.Equal(item.GetProperty("tag").GetProperty("stroke").GetInt32(), tag.GetProperty("stroke").GetInt32());

        foreach (var bad in new Dictionary<string, object?>[] { new() { ["shape"] = "Star" }, new() { ["shape"] = "2" }, new() { ["fill"] = 10 } })
        {
            await FailsAsync(client, "edit_item", new() { ["itemId"] = topic, ["expectedRevisionId"] = Id(tagged, "revisionId"), ["tag"] = bad });
        }
    }

    [Fact]
    public async Task An_agent_labels_a_version_and_removes_the_label_W_14_11()
    {
        var (topic, document) = await NewDocumentAsync("<p>Draft</p>");
        var revision = (await StoredAsync(document)).RevisionId;
        await using var client = await ConnectAsync(await NewTokenAsync());

        async Task<string?> LabelAsync() =>
            (await CallAsync(client, "get_history", new() { ["itemId"] = document })).EnumerateArray()
                .First(r => Id(r, "revisionId") == revision).GetProperty("label").GetString();

        // Another item's revision is refused.
        await FailsAsync(client, "label_version", new() { ["itemId"] = topic, ["revisionId"] = revision, ["label"] = "No" });
        await CallAsTextAsync(client, "label_version", new() { ["itemId"] = document, ["revisionId"] = revision, ["label"] = "First draft" });
        Assert.Equal("First draft", await LabelAsync());

        await FailsAsync(client, "remove_version_label", new() { ["itemId"] = topic, ["revisionId"] = revision });
        await CallAsTextAsync(client, "remove_version_label", new() { ["itemId"] = document, ["revisionId"] = revision });
        Assert.Null(await LabelAsync());
    }

    [Fact]
    public async Task An_agent_finds_a_deleted_item_and_brings_it_back_W_14_11()
    {
        var (topic, _) = await NewDocumentAsync();
        var node = await NodeAsync(topic);
        await using var client = await ConnectAsync(await NewTokenAsync());
        await CallAsTextAsync(client, "delete_item", new() { ["itemId"] = topic, ["expectedRevisionId"] = node.RevisionId });

        var deleted = Assert.Single((await CallAsync(client, "list_deleted", new() { ["universeId"] = _universeId })).GetProperty("items").EnumerateArray());
        Assert.Equal(topic, Id(deleted, "itemId"));
        Assert.Equal(1, deleted.GetProperty("containedItems").GetInt32());
        Assert.True(deleted.GetProperty("deletedByAgent").GetBoolean());

        await CallAsync(client, "undelete_item", new() { ["itemId"] = topic });
        Assert.Equal(0, (await CallAsync(client, "list_deleted", new() { ["universeId"] = _universeId })).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task An_agent_places_items_first_and_before_a_sibling_W_14_11()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = _universeId });
        var type = Id(structure.GetProperty("itemTypes").EnumerateArray().First(t => Text(t, "name") == "Topic"));

        var b = await CreateAsync(client, _rootId, type, "B");
        var a = await CreateAsync(client, _rootId, type, "A", new() { ["first"] = true });
        var c = await CreateAsync(client, _rootId, type, "C");
        await CreateAsync(client, _rootId, type, "B2", new() { ["beforeItemId"] = Id(c) });

        async Task<List<string>> OrderAsync()
        {
            var tree = await CallAsync(client, "get_tree", new() { ["itemId"] = _rootId, ["maxDepth"] = 1 });
            return [.. tree.GetProperty("items").EnumerateArray().Where(i => Id(i, "typeId") == type).Select(i => Text(i, "name"))];
        }

        Assert.Equal(["A", "B", "B2", "C"], await OrderAsync());

        var moved = await CallAsync(client, "move_item", new() { ["itemId"] = Id(c), ["expectedRevisionId"] = Id(c, "revisionId"), ["newParentItemId"] = _rootId, ["first"] = true });
        Assert.Equal(["C", "A", "B", "B2"], await OrderAsync());
        await CallAsync(client, "move_item", new() { ["itemId"] = Id(c), ["expectedRevisionId"] = Id(moved, "revisionId"), ["newParentItemId"] = _rootId, ["beforeItemId"] = Id(b) });
        Assert.Equal(["A", "C", "B", "B2"], await OrderAsync());

        await FailsAsync(client, "create_item", new() { ["parentItemId"] = _rootId, ["typeId"] = type, ["name"] = "X", ["first"] = true, ["beforeItemId"] = Id(a) });
    }

    [Fact]
    public async Task The_new_write_tools_are_refused_while_the_universe_is_protected_W_14_5()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());
        var h = await NewHistoryAsync(client);
        var person = Id(await CreateAsync(client, h.Root, h.Type("Person"), "Ada"));
        var faction = Id(await CreateAsync(client, h.Root, h.Type("Faction"), "Guild"));
        var linkType = Id(h.Named("linkTypes", "Member of"));
        var link = Id(await CallAsync(client, "add_link", new() { ["sourceItemId"] = person, ["targetItemId"] = faction, ["linkTypeId"] = linkType }), "linkId");
        var notes = Id(await CreateAsync(client, person, h.Type("Planning Document"), "Notes"));
        var revision = (await StoredAsync(notes)).RevisionId;
        await ProtectAsync(h.Id);

        foreach (var (tool, args) in new (string, Dictionary<string, object?>)[]
        {
            ("add_link", new() { ["sourceItemId"] = person, ["targetItemId"] = faction, ["linkTypeId"] = linkType, ["start"] = "1900" }),
            ("edit_link_period", new() { ["itemId"] = person, ["linkId"] = link, ["start"] = "1900", ["end"] = "" }),
            ("remove_link", new() { ["itemId"] = person, ["linkId"] = link }),
            ("label_version", new() { ["itemId"] = notes, ["revisionId"] = revision, ["label"] = "No" }),
            ("remove_version_label", new() { ["itemId"] = notes, ["revisionId"] = revision }),
        })
        {
            Assert.Contains("protected", await FailsAsync(client, tool, args), StringComparison.Ordinal);
        }
    }

    /// <summary>For tools that answer with a sentence, not JSON.</summary>
    private static async Task CallAsTextAsync(ModelContextProtocol.Client.McpClient client, string tool, Dictionary<string, object?> args)
    {
        var result = await client.CallToolAsync(tool, args);
        Assert.False(result.IsError == true, $"{tool} failed.");
    }
}
