using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Tests;

/// <summary>What the tools say so that a small model can use them (W-14.13).</summary>
public sealed partial class McpEndpointTests
{
    /// <summary>A universe whose chapters hold one scene each, as the model in question designed it.</summary>
    private async Task<(Guid Id, Guid Root)> NewFictionAsync()
    {
        var structure = new StructureBlueprint
        {
            Name = "Fiction",
            Views = [new() { Key = "library", Name = "Library" }],
            ItemTypes =
            [
                new() { Key = "series", Name = "Series", Plural = "Series", View = "library" },
                new() { Key = "book", Name = "Book", Plural = "Books" },
                new() { Key = "chapter", Name = "Chapter", Plural = "Chapters" },
                new() { Key = "scene", Name = "Scene", Plural = "Scenes", HasDocument = true },
            ],
            Contains =
            [
                new() { Parent = "series", Child = "book" },
                new() { Parent = "book", Child = "chapter" },
                new() { Parent = "chapter", Child = "scene", Show = "editButton", CreateAutomatically = true },
            ],
        }.Build().Structure!;
        return await AsPersonAsync(async sp =>
        {
            var templates = sp.GetRequiredService<TemplateService>();
            var template = await templates.CreateAsync("Fiction", "", structure);
            var universe = await sp.GetRequiredService<UniverseService>().CreateFromTemplateAsync(template.Id, "Fiction");
            var agents = sp.GetRequiredService<AgentService>();
            await agents.RequestAsync(universe.Id);
            await agents.ApproveAsync(universe.Id);
            return (universe.Id, universe.RootNodeId);
        });
    }

    private static Task<JsonElement> NewItemAsync(McpClient client, Guid parent, string type, string name) =>
        CallAsync(client, "create_item", new() { ["parentItemId"] = parent, ["typeId"] = type, ["name"] = name });

    [Fact]
    public async Task The_structure_reads_in_keys_and_both_directions_W_14_13()
    {
        var (id, _) = await NewFictionAsync();
        await using var client = await ConnectAsync(await NewTokenAsync());

        var structure = await CallAsync(client, "get_structure", new() { ["universeId"] = id });

        var types = structure.GetProperty("itemTypes").EnumerateArray().ToList();
        JsonElement Keyed(string key) => types.Single(t => Text(t, "key") == key);
        static string[] Keys(JsonElement type, string list) => [.. type.GetProperty(list).EnumerateArray().Select(k => k.GetString()!)];
        Assert.Equal("planningDocument", Text(types[^1], "key"));
        Assert.Contains("holds nothing", Text(types[^1], "about"), StringComparison.Ordinal);
        Assert.Equal(["series"], Keys(Keyed("book"), "goesUnder"));
        Assert.Equal(["scene"], Keys(Keyed("chapter"), "onlyOne"));
        Assert.DoesNotContain("book", Keys(Keyed("universe"), "holds"));
        Assert.Contains("only one per Chapter", Text(structure, "outline"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Items_are_made_by_key_and_the_answer_says_what_was_made_W_14_13()
    {
        var (_, root) = await NewFictionAsync();
        await using var client = await ConnectAsync(await NewTokenAsync());

        var series = await NewItemAsync(client, root, "series", "Saga");
        var book = await NewItemAsync(client, Id(series), "Book", "One");
        var chapter = await NewItemAsync(client, Id(book), "chapter", "First");

        Assert.Equal("Series", Text(series, "typeName"));
        Assert.Equal(JsonValueKind.Null, series.GetProperty("note").ValueKind);
        Assert.Equal("Scene", Text(Assert.Single(chapter.GetProperty("alsoCreated").EnumerateArray()), "typeName"));
        var again = await NewItemAsync(client, root, "series", "saga");
        Assert.Contains($"already a Series named 'Saga' here (item {Id(series)})", Text(again, "note"), StringComparison.Ordinal);
        var tree = await CallAsync(client, "get_tree", new() { ["itemId"] = root });
        Assert.All(tree.GetProperty("items").EnumerateArray(), i => Assert.NotEqual("", Text(i, "typeName")));
        Assert.Contains("series, book", await FailsAsync(client, "create_item",
            new() { ["parentItemId"] = root, ["typeId"] = "saga", ["name"] = "X" }), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_placement_names_the_item_and_says_what_would_work_W_14_13()
    {
        var (_, root) = await NewFictionAsync();
        await using var client = await ConnectAsync(await NewTokenAsync());
        var notes = await NewItemAsync(client, root, "planningDocument", "The Optimization of Chaos");

        var underNotes = await FailsAsync(client, "create_item", new() { ["parentItemId"] = Id(notes), ["typeId"] = "book", ["name"] = "B" });
        var underRoot = await FailsAsync(client, "create_item", new() { ["parentItemId"] = root, ["typeId"] = "book", ["name"] = "B" });

        Assert.Contains("'The Optimization of Chaos'", underNotes, StringComparison.Ordinal);
        Assert.Contains("A Planning Document holds nothing.", underNotes, StringComparison.Ordinal);
        Assert.Contains("A Book goes under: Series (key series).", underNotes, StringComparison.Ordinal);
        Assert.Contains("A Universe holds: Series (key series)", underRoot, StringComparison.Ordinal);

        var series = await NewItemAsync(client, root, "series", "Saga");
        var book = await NewItemAsync(client, Id(series), "book", "One");
        var moved = await FailsAsync(client, "move_item",
            new() { ["itemId"] = Id(book), ["expectedRevisionId"] = Id(book, "revisionId"), ["newParentItemId"] = root });
        Assert.Contains("A Book goes under: Series (key series).", moved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_saved_design_warns_of_one_child_rules_and_templates_come_on_request_W_14_13()
    {
        await using var client = await ConnectAsync(await NewTokenAsync());

        var start = await CallAsync(client, "start_universe_design", new() { ["template"] = "trwedit3 classic" });
        var templates = start.GetProperty("templates").EnumerateArray().ToList();
        var chosen = Assert.Single(templates, t => t.GetProperty("design").ValueKind != JsonValueKind.Null);
        Assert.DoesNotContain("null", chosen.GetProperty("design").GetRawText(), StringComparison.Ordinal);
        var saved = await CallAsync(client, "save_universe_design", new() { ["design"] = chosen.GetProperty("design") });

        Assert.Contains("Each Scene holds only one Story Text",
            string.Join(" ", saved.GetProperty("warnings").EnumerateArray().Select(w => w.GetString())), StringComparison.Ordinal);
        var tool = (await client.ListToolsAsync()).Single(t => t.Name == "save_universe_design");
        Assert.DoesNotContain("\"null\"", tool.JsonSchema.GetRawText(), StringComparison.Ordinal);
    }
}
