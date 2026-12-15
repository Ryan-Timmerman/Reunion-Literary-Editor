using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Statistics;

/// <summary>A node type as statistics need it.</summary>
public sealed record StatisticsType(Guid Id, string Name, string PluralName, bool HasDocument, ManuscriptRole Role, bool IsRoot, string ColorHex);

/// <summary>
/// A live node as statistics need it: where it is, its type, and the words in its document (0 when it has none).
/// Items are given in sibling order, which the results keep.
/// </summary>
public sealed record StatisticsItem(Guid Id, Guid? ParentId, string Name, Guid TypeId, int Words);

/// <summary>
/// A node with the words in everything below it (F-18.1, F-80.1). <see cref="StoryWords"/> are the words of documents whose type has the
/// <see cref="ManuscriptRole.Text"/> role (the manuscript's text); <see cref="PlanWords"/> are the words of every other document.
/// Document nodes themselves aren't listed: their words belong to the node they sit under.
/// </summary>
public sealed record StatisticsNode(
    Guid NodeId, Guid TypeId, string Name, string TypeName, string ColorHex, int StoryWords, int PlanWords, int Documents,
    IReadOnlyList<StatisticsNode> Children)
{
    public int Words => StoryWords + PlanWords;
}

/// <summary>One node type's row in the universe summary (F-80.1): how many nodes, and the documents owned by them.</summary>
public sealed record StatisticsTypeRow(Guid TypeId, string Name, string PluralName, string ColorHex, int Nodes, int Documents, int Words);

/// <summary>One slice of the words in a universe (F-80.1 "share of words"): story text, story plans, or the plans of one other section.</summary>
public sealed record StatisticsShare(string Label, int Documents, int Words);

/// <summary>What F-80 shows: the story hierarchy, a row per node type, and where the words are.</summary>
public sealed record UniverseStatistics(
    int StoryWords, int TotalWords, int TotalDocuments,
    IReadOnlyList<StatisticsNode> Story, IReadOnlyList<StatisticsTypeRow> Types, IReadOnlyList<StatisticsShare> Shares);

/// <summary>
/// Word, document and node counts for a universe or for one element (F-18.1, F-80), from nodes and word counts already read. It only
/// adds up: the words come from <c>WordCounter</c> when a revision was saved (R-13), and pages and read time are
/// <c>DocumentMetrics</c> of these counts. Which types are "story" is read from the structure, never from names (A.12): a type is a
/// story type when it has a manuscript role, or when a child rule lets it hold one (Series holds Books).
/// </summary>
public static class StatisticsCalculator
{
    /// <summary>Statistics for the whole universe.</summary>
    public static UniverseStatistics Universe(
        IReadOnlyList<StatisticsType> types, IReadOnlyList<(Guid Parent, Guid Child)> childRules, IReadOnlyList<StatisticsItem> items)
    {
        var typeById = types.ToDictionary(t => t.Id);
        var storyTypes = StoryTypes(types, childRules);
        var itemById = items.ToDictionary(i => i.Id);
        var childrenOf = items.Where(i => i.ParentId is not null).ToLookup(i => i.ParentId!.Value);

        // Each document counts for one place: story text, the plans of the story, or the plans of the section it is in.
        var shares = new Dictionary<string, (int Documents, int Words, int Order)>(StringComparer.Ordinal);
        var perType = types.ToDictionary(t => t.Id, _ => (Nodes: 0, Documents: 0, Words: 0));
        var storyWords = 0;
        var totalWords = 0;
        var totalDocuments = 0;
        foreach (var item in items)
        {
            var type = typeById[item.TypeId];
            if (!type.HasDocument)
            {
                perType[type.Id] = perType[type.Id] with { Nodes = perType[type.Id].Nodes + 1 };
                continue;
            }

            totalWords += item.Words;
            totalDocuments++;
            var owner = item.ParentId is { } p && itemById.TryGetValue(p, out var o) ? o : null;
            if (owner is not null)
            {
                var row = perType[owner.TypeId];
                perType[owner.TypeId] = row with { Documents = row.Documents + 1, Words = row.Words + item.Words };
            }

            string label;
            if (type.Role == ManuscriptRole.Text)
            {
                storyWords += item.Words;
                label = "Story text";
            }
            else
            {
                var section = TopLevelAncestor(item, itemById, typeById);
                label = section is null ? "Universe plans" : storyTypes.Contains(section.Id) ? "Story plans" : section.PluralName;
            }

            var order = label switch { "Story text" => 0, "Story plans" => 1, _ => 2 };
            var current = shares.GetValueOrDefault(label);
            shares[label] = (current.Documents + 1, current.Words + item.Words, order);
        }

        var root = items.FirstOrDefault(i => i.ParentId is null);
        var story = root is null
            ? []
            : (IReadOnlyList<StatisticsNode>)[.. childrenOf[root.Id].Select(c => Build(c, typeById, storyTypes, childrenOf, onlyStory: true)).OfType<StatisticsNode>()];

        var typeRows = types
            .Where(t => !t.IsRoot && !t.HasDocument)
            .Select(t => new StatisticsTypeRow(t.Id, t.Name, t.PluralName, t.ColorHex, perType[t.Id].Nodes, perType[t.Id].Documents, perType[t.Id].Words))
            .Where(r => r.Nodes > 0 || r.Documents > 0)
            .ToList();
        var shareRows = shares
            .OrderBy(s => s.Value.Order).ThenBy(s => s.Key, StringComparer.Ordinal)
            .Select(s => new StatisticsShare(s.Key, s.Value.Documents, s.Value.Words))
            .ToList();
        return new UniverseStatistics(storyWords, totalWords, totalDocuments, story, typeRows, shareRows);
    }

    /// <summary>One element with everything below it (F-18.1); null if it isn't among the items or is a document itself.</summary>
    public static StatisticsNode? Element(
        Guid nodeId, IReadOnlyList<StatisticsType> types, IReadOnlyList<(Guid Parent, Guid Child)> childRules, IReadOnlyList<StatisticsItem> items)
    {
        var typeById = types.ToDictionary(t => t.Id);
        var childrenOf = items.Where(i => i.ParentId is not null).ToLookup(i => i.ParentId!.Value);
        var item = items.FirstOrDefault(i => i.Id == nodeId);
        return item is null ? null : Build(item, typeById, StoryTypes(types, childRules), childrenOf, onlyStory: false);
    }

    /// <summary>The types with a manuscript role, and every type that a child rule lets hold one of them (directly or through others).</summary>
    public static HashSet<Guid> StoryTypes(IReadOnlyList<StatisticsType> types, IReadOnlyList<(Guid Parent, Guid Child)> childRules)
    {
        var story = types.Where(t => t.Role != ManuscriptRole.None).Select(t => t.Id).ToHashSet();
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (parent, child) in childRules)
            {
                if (story.Contains(child) && story.Add(parent))
                {
                    changed = true;
                }
            }
        }

        return story;
    }

    /// <summary>The element's own subtree. A document node returns null: its words are counted in its owner.</summary>
    private static StatisticsNode? Build(
        StatisticsItem item, Dictionary<Guid, StatisticsType> typeById, HashSet<Guid> storyTypes,
        ILookup<Guid, StatisticsItem> childrenOf, bool onlyStory)
    {
        var type = typeById[item.TypeId];
        if (type.HasDocument || (onlyStory && !storyTypes.Contains(type.Id)))
        {
            return null;
        }

        var storyWords = 0;
        var planWords = 0;
        var documents = 0;
        var children = new List<StatisticsNode>();
        foreach (var child in childrenOf[item.Id])
        {
            var childType = typeById[child.TypeId];
            if (childType.HasDocument)
            {
                documents++;
                if (childType.Role == ManuscriptRole.Text)
                {
                    storyWords += child.Words;
                }
                else
                {
                    planWords += child.Words;
                }

                continue;
            }

            if (Build(child, typeById, storyTypes, childrenOf, onlyStory) is { } built)
            {
                children.Add(built);
            }
            else
            {
                // A node left out of the list still adds to the total of the one it sits under.
                var all = Build(child, typeById, storyTypes, childrenOf, onlyStory: false);
                if (all is not null)
                {
                    storyWords += all.StoryWords;
                    planWords += all.PlanWords;
                    documents += all.Documents;
                }
            }
        }

        return new StatisticsNode(
            item.Id, type.Id, item.Name, type.Name, type.ColorHex,
            storyWords + children.Sum(c => c.StoryWords), planWords + children.Sum(c => c.PlanWords), documents + children.Sum(c => c.Documents), children);
    }

    /// <summary>The type of the node at the top of the document's branch (the child of the root it sits under); null when it sits on the root.</summary>
    private static StatisticsType? TopLevelAncestor(StatisticsItem document, Dictionary<Guid, StatisticsItem> itemById, Dictionary<Guid, StatisticsType> typeById)
    {
        var at = document.ParentId is { } first && itemById.TryGetValue(first, out var firstItem) ? firstItem : null;
        StatisticsItem? top = null;
        for (var depth = 0; at is not null && depth < 10_000; depth++)
        {
            if (typeById[at.TypeId].IsRoot)
            {
                break;
            }

            top = at;
            at = at.ParentId is { } up && itemById.TryGetValue(up, out var upItem) ? upItem : null;
        }

        return top is null ? null : typeById[top.TypeId];
    }
}
