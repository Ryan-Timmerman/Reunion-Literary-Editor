namespace ReunionLiterary.LoadTest;

/// <summary>Simulated people browsing and editing alongside the upload: searches, trees, items, documents, histories, renames.</summary>
public static class Readers
{
    private static readonly string[] Searches = ["lamp", "kettle", "queue", "Assistant", "ladder", "Gullstone", "flame", "form", "soup", "tide"];

    public static async Task RunAsync(AgentPool agents, Journal journal, Guid universeId, int count, CancellationToken stop)
    {
        await Task.WhenAll(Enumerable.Range(0, count).Select(async i =>
        {
            var random = new Random(i);
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await OneAsync(agents, journal, universeId, random, stop);
                    await Task.Delay(random.Next(100, 600), stop);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // Counted by the statistics; a reader carries on like a person would.
                    await Task.Delay(1000, CancellationToken.None);
                }
            }
        }));
    }

    private static async Task OneAsync(AgentPool agents, Journal journal, Guid universeId, Random random, CancellationToken ct)
    {
        var entries = journal.Entries;
        var documents = entries.Where(e => e.Key.EndsWith("#text", StringComparison.Ordinal)).Select(e => e.Value).ToList();
        var items = entries.Where(e => !e.Key.EndsWith("#text", StringComparison.Ordinal)).Select(e => e.Value).ToList();
        var choice = random.Next(100);
        if (choice < 20 || items.Count == 0 || documents.Count == 0)
        {
            await agents.CallAsync("search", Uploader.Args(("universeId", universeId), ("text", Searches[random.Next(Searches.Length)])), ct);
            return;
        }

        var item = items[random.Next(items.Count)];
        if (choice < 45)
        {
            await agents.CallAsync("read_document", Uploader.Args(("itemId", documents[random.Next(documents.Count)])), ct);
        }
        else if (choice < 65)
        {
            await agents.CallAsync("get_tree", Uploader.Args(("itemId", item), ("maxDepth", 2)), ct);
        }
        else if (choice < 85)
        {
            await agents.CallAsync("get_item", Uploader.Args(("itemId", item)), ct);
        }
        else if (choice < 93)
        {
            // get_history answers with a list, which is still JSON.
            await agents.CallAsync("get_history", Uploader.Args(("itemId", item)), ct);
        }
        else
        {
            // Edits an item as a person would, then puts it back, so the load leaves history but no marks on the story.
            var current = await agents.CallAsync("get_item", Uploader.Args(("itemId", item)), ct);
            var description = current.GetProperty("description").GetString()!;
            var edited = await agents.CallAsync("edit_item", Uploader.Args(
                ("itemId", item), ("expectedRevisionId", current.GetProperty("revisionId").GetGuid()), ("description", description + " (checked)")), ct);

            // Not cancelled: stopping now would leave the mark behind.
            await agents.CallAsync("edit_item", Uploader.Args(
                ("itemId", item), ("expectedRevisionId", edited.GetProperty("revisionId").GetGuid()), ("description", description)), CancellationToken.None);
        }
    }
}
