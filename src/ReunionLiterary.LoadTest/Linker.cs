using System.Text.Json;

namespace ReunionLiterary.LoadTest;

/// <summary>
/// Links what an earlier upload created. A pair is linked when the link type's rules allow it and one item's text (or that of anything
/// under it) names the other, so every link means something. Safe to run again: the journal lists what has been added.
/// </summary>
public sealed class Linker(AgentPool agents, Journal journal, Action<string> log)
{
    private sealed record Node(Guid Id, Guid Type, string[] Names, string Own, string Under);

    private int _added;
    private int _failures;

    public int Added => _added;

    public int Failures => _failures;

    public async Task LinkAsync(Guid universeId, Item root, bool dryRun, CancellationToken ct = default)
    {
        var structure = await agents.CallAsync("get_structure", Uploader.Args(("universeId", universeId)), ct);
        var types = structure.GetProperty("itemTypes").EnumerateArray()
            .ToDictionary(t => t.GetProperty("name").GetString()!, t => t.GetProperty("id").GetGuid(), StringComparer.OrdinalIgnoreCase);
        var nodes = Nodes(root, types);
        var plan = Plan(nodes, structure.GetProperty("linkTypes").EnumerateArray().ToList())
            .Where(p => !journal.TryGet(p.Key, out _)).ToList();
        log($"{nodes.Count} items, {plan.Count} links to add.");
        foreach (var group in plan.GroupBy(p => p.TypeName))
        {
            log($"  {group.Key}: {group.Count()}");
        }

        if (dryRun)
        {
            return;
        }

        await Parallel.ForEachAsync(plan, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = ct }, async (link, token) =>
        {
            try
            {
                var made = await agents.CallAsync("add_link", Uploader.Args(
                    ("sourceItemId", link.Source), ("targetItemId", link.Target), ("linkTypeId", link.Type)), token);
                journal.Add(link.Key, made.GetProperty("linkId").GetGuid());
                Interlocked.Increment(ref _added);
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                if (Interlocked.Increment(ref _failures) <= 10)
                {
                    log($"Failed {link.TypeName} {link.Source} > {link.Target}: {ex.Message}");
                }
            }
        });
    }

    /// <summary>The uploaded items, with a scene's text on its Story Text, which is the item that holds it in the universe.</summary>
    private List<Node> Nodes(Item root, Dictionary<string, Guid> types)
    {
        var items = root.Descendants().ToList();
        var firsts = items.Where(i => i.Type == "Person").Select(i => FirstName(i.Name)).CountBy(n => n).ToDictionary(c => c.Key, c => c.Value);
        var nodes = new List<Node>();
        foreach (var item in items)
        {
            if (!journal.TryGet(item.Key, out var id))
            {
                continue;
            }

            var under = string.Join('\n', item.Descendants().Prepend(item).SelectMany(i => new[] { i.Name, i.Description, i.Text }));
            var scene = item.Type == "Scene";
            string[] names = item.Type == "Person" && firsts[FirstName(item.Name)] == 1 ? [item.Name, FirstName(item.Name)] : [item.Name];
            nodes.Add(new Node(id, types[item.Type], names, $"{item.Description}\n{(scene ? "" : item.Text)}", under));
            if (scene && journal.TryGet(item.Key + "#text", out var textId))
            {
                nodes.Add(new Node(textId, types["Story Text"], [], item.Text ?? "", item.Text ?? ""));
            }
        }

        return nodes;
    }

    private static string FirstName(string name) => name.Split(' ')[0] is "Old" or "Mother" or "Brother" or "The" ? name : name.Split(' ')[0];

    private static List<(string Key, Guid Type, string TypeName, Guid Source, Guid Target)> Plan(List<Node> nodes, List<JsonElement> linkTypes)
    {
        // Who names whom, once for every link type: in its own words, or anywhere under it.
        var named = nodes.Where(n => n.Names.Length > 0).ToList();
        HashSet<Guid> Names(string text) => [.. named.Where(n => n.Names.Any(name => ContainsWord(text, name))).Select(n => n.Id)];
        var own = nodes.AsParallel().ToDictionary(n => n.Id, n => Names(n.Own));
        var under = nodes.AsParallel().ToDictionary(n => n.Id, n => Names(n.Under));

        var plan = new List<(string, Guid, string, Guid, Guid)>();
        foreach (var type in linkTypes)
        {
            var id = type.GetProperty("id").GetGuid();
            var name = type.GetProperty("name").GetString()!;
            var directional = type.GetProperty("directional").GetBoolean();
            var rules = type.GetProperty("rules").EnumerateArray()
                .Select(r => (Source: Optional(r, "sourceTypeId"), Target: Optional(r, "targetTypeId"))).ToList();
            bool Matches(Guid source, Guid target) =>
                rules.Count == 0 || rules.Any(r => (r.Source ?? source) == source && (r.Target ?? target) == target);
            bool Allowed(Node s, Node t) => Matches(s.Type, t.Type) || (!directional && Matches(t.Type, s.Type));

            // A rule naming only the source (a document referring to anything) goes by the source's own words. A rule naming both (a
            // person appearing in a book) goes by everything under either end.
            var seen = new HashSet<(Guid, Guid)>();
            foreach (var source in nodes)
            {
                foreach (var target in nodes)
                {
                    if (source.Id == target.Id || !Allowed(source, target))
                    {
                        continue;
                    }

                    var broad = rules.Any(r => r.Source == source.Type && r.Target == target.Type);
                    var related = own[source.Id].Contains(target.Id)
                        || (broad && (under[target.Id].Contains(source.Id) || under[source.Id].Contains(target.Id)));
                    if (related && (directional || !seen.Contains((target.Id, source.Id))) && seen.Add((source.Id, target.Id)))
                    {
                        plan.Add(($"link:{id}:{source.Id}:{target.Id}", id, name, source.Id, target.Id));
                    }
                }
            }
        }

        return plan;
    }

    private static Guid? Optional(JsonElement rule, string property) =>
        rule.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetGuid() : null;

    private static bool ContainsWord(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); at >= 0;
            at = text.IndexOf(word, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + word.Length;
            if ((at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end])))
            {
                return true;
            }
        }

        return false;
    }
}
