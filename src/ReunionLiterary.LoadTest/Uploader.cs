using System.Text.Json;

namespace ReunionLiterary.LoadTest;

/// <summary>Creates the story in a universe through the agent tools. Safe to run again: what the journal lists is skipped.</summary>
public sealed class Uploader(AgentPool agents, Journal journal, Action<string> log)
{
    private const string Markdown = "markdown";
    private Dictionary<string, Guid> _types = [];
    private int _failures;

    /// <summary>Items that could not be created or written; a second run tries them again.</summary>
    public int Failures => _failures;

    public static Dictionary<string, object?> Args(params (string Name, object? Value)[] values) => values.ToDictionary(v => v.Name, v => v.Value);

    /// <summary>The universe to fill: the one named, or the only one the token can use.</summary>
    public static async Task<JsonElement> FindUniverseAsync(AgentPool agents, string? wanted, CancellationToken ct = default)
    {
        var all = (await agents.CallAsync("list_universes", [], ct)).GetProperty("universes").EnumerateArray().ToList();
        var matches = all.Where(u => wanted is null
            || string.Equals(u.GetProperty("name").GetString(), wanted, StringComparison.OrdinalIgnoreCase)
            || string.Equals(u.GetProperty("id").GetString(), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count == 1
            ? matches[0]
            : throw new InvalidOperationException(
                $"Pick one universe with --universe. The token can use: {string.Join(", ", all.Select(u => u.GetProperty("name").GetString()))}");
    }

    public async Task UploadAsync(JsonElement universe, Item root, CancellationToken ct = default)
    {
        var structure = await agents.CallAsync("get_structure", Args(("universeId", universe.GetProperty("id").GetGuid())), ct);
        var types = structure.GetProperty("itemTypes").EnumerateArray().ToList();
        _types = types.ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("id").GetGuid(), StringComparer.OrdinalIgnoreCase);
        Check(types, root);
        await ChildrenAsync(universe.GetProperty("rootItemId").GetGuid(), root, ct);
    }

    /// <summary>Stops before anything is created if the universe's structure can't hold the story.</summary>
    private void Check(List<JsonElement> types, Item root)
    {
        var allowed = types.ToDictionary(
            t => t.GetProperty("name").GetString()!,
            t => t.GetProperty("allowedChildTypeIds").EnumerateArray().Select(i => i.GetGuid()).ToHashSet(),
            StringComparer.OrdinalIgnoreCase);
        var pairs = root.Descendants().Prepend(root).SelectMany(p => p.Children.Select(c => (Parent: p.Type, Child: c.Type)))
            .Append(("Scene", "Story Text")).Distinct().ToList();
        var missing = pairs.Where(p => !allowed.TryGetValue(p.Item1, out var children) || !_types.TryGetValue(p.Item2, out var id) || !children.Contains(id))
            .Select(p => $"{p.Item1} > {p.Item2}").ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "The universe's structure doesn't allow: " + string.Join(", ", missing) + ". Use a universe made from TRWEdit3 Classic.");
        }
    }

    private async Task ChildrenAsync(Guid parentId, Item parent, CancellationToken ct)
    {
        var created = new List<(Item Item, Guid Id, JsonElement? New)>();
        if (parent.Ordered)
        {
            foreach (var child in parent.Children)
            {
                if (await TryCreateAsync(parentId, child, ct) is { } result)
                {
                    created.Add(result);
                }
            }
        }
        else
        {
            var results = await Task.WhenAll(parent.Children.Select(c => TryCreateAsync(parentId, c, ct)));
            created.AddRange(results.Where(r => r is not null).Select(r => r!.Value));
        }

        await Task.WhenAll(created.Select(async c =>
        {
            if (c.Item.Text is not null)
            {
                await GuardAsync(c.Item, () => WriteAsync(c.Id, c.Item, c.New, ct), ct);
            }

            await ChildrenAsync(c.Id, c.Item, ct);
        }));
    }

    private async Task<(Item Item, Guid Id, JsonElement? New)?> TryCreateAsync(Guid parentId, Item item, CancellationToken ct)
    {
        if (journal.TryGet(item.Key, out var known))
        {
            return (item, known, null);
        }

        (Item, Guid, JsonElement?)? result = null;
        await GuardAsync(item, async () =>
        {
            var made = await agents.CallAsync("create_item", Args(
                ("parentItemId", parentId), ("typeId", _types[item.Type]), ("name", item.Name),
                ("description", item.Description.Length == 0 ? null : item.Description)), ct);
            var id = made.GetProperty("id").GetGuid();
            journal.Add(item.Key, id);
            result = (item, id, made);
        }, ct);
        return result;
    }

    private async Task WriteAsync(Guid itemId, Item item, JsonElement? made, CancellationToken ct)
    {
        var done = item.Key + "#text";
        if (journal.TryGet(done, out _))
        {
            return;
        }

        var target = itemId;
        if (item.Type == "Scene")
        {
            target = await StoryTextAsync(itemId, ct);
        }

        // A new document item says its revision; otherwise read it, and leave alone a document that already has text.
        Guid revision;
        if (item.Type != "Scene" && made is { } m && m.GetProperty("documentRevisionId").ValueKind == JsonValueKind.String)
        {
            revision = m.GetProperty("documentRevisionId").GetGuid();
        }
        else
        {
            var document = await agents.CallAsync("read_document", Args(("itemId", target), ("format", Markdown)), ct);
            if (document.GetProperty("words").GetInt32() > 0)
            {
                journal.Add(done, target);
                return;
            }

            revision = document.GetProperty("revisionId").GetGuid();
        }

        await agents.CallAsync("save_document", Args(("itemId", target), ("expectedRevisionId", revision), ("content", item.Text)), ct);
        journal.Add(done, target);
    }

    /// <summary>The scene's Story Text: made with the scene in the standard structure, created here if the structure doesn't.</summary>
    private async Task<Guid> StoryTextAsync(Guid sceneId, CancellationToken ct)
    {
        var type = _types["Story Text"];
        var tree = await agents.CallAsync("get_tree", Args(("itemId", sceneId), ("maxDepth", 1)), ct);
        foreach (var child in tree.GetProperty("items").EnumerateArray())
        {
            if (child.GetProperty("typeId").GetGuid() == type)
            {
                return child.GetProperty("id").GetGuid();
            }
        }

        var made = await agents.CallAsync("create_item", Args(("parentItemId", sceneId), ("typeId", type), ("name", "Story Text")), ct);
        return made.GetProperty("id").GetGuid();
    }

    /// <summary>One item's failure is counted and reported, and doesn't stop the rest.</summary>
    private async Task GuardAsync(Item item, Func<Task> action, CancellationToken ct)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Interlocked.Increment(ref _failures);
            log($"Failed {item.Key} ({item.Type}): {ex.Message}");
        }
    }
}
