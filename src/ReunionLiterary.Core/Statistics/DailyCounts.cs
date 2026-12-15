using System.Globalization;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Statistics;

/// <summary>A node's revision as the daily counts need it: where the node was from <see cref="At"/> on, and whether it was deleted.</summary>
public sealed record NodeChange(DateTime At, Guid NodeId, Guid? ParentId, bool Deleted);

/// <summary>A document's revision: how many words the node's document had from <see cref="At"/> on.</summary>
public sealed record DocumentChange(DateTime At, Guid NodeId, int Words);

/// <summary>One day with edits: the last change of that day (UTC) and the values the table's columns hold as the universe stood then.</summary>
public sealed record DailyRow(DateOnly Day, DateTime At, IReadOnlyList<int> Values);

/// <summary>What a column of a <see cref="DailyTable"/> counts, so a chart can keep words and node counts on separate scales.</summary>
public enum DailyColumnKind
{
    /// <summary>Words: story, plan, total, or the story words below a child.</summary>
    Words = 0,

    /// <summary>Documents or the nodes of one type.</summary>
    Count = 1,
}

/// <summary>The daily counts of a universe or of one element (F-81, F-18.2), ready to write as CSV or draw as a chart.</summary>
public sealed record DailyTable(IReadOnlyList<string> Columns, IReadOnlyList<DailyRow> Rows)
{
    /// <summary>What each column counts, one per column; empty when not known (then every column is words).</summary>
    public IReadOnlyList<DailyColumnKind> Kinds { get; init; } = [];

    /// <summary>The node type a column counts, or null (one per column; empty when not known). Lets a chart use the type's color.</summary>
    public IReadOnlyList<Guid?> TypeIds { get; init; } = [];

    /// <summary>What column <paramref name="index"/> counts.</summary>
    public DailyColumnKind KindOf(int index) => index < Kinds.Count ? Kinds[index] : DailyColumnKind.Words;

    /// <summary>The node type column <paramref name="index"/> counts, if any.</summary>
    public Guid? TypeOf(int index) => index < TypeIds.Count ? TypeIds[index] : null;

    /// <summary>The table as CSV: a header with "Date" first, then a line per day with edits.</summary>
    public string ToCsv() => Csv.Lines(
        Rows.Select(r => (IEnumerable<string>)[r.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), .. r.Values.Select(v => Csv.Number(v))])
            .Prepend(["Date", .. Columns.Select(Csv.Text)]));
}

/// <summary>
/// Replays a universe's history to count words and nodes on every day with edits (F-81.1, F-18.2). Rather than rebuilding a snapshot for
/// each day, it applies the stored revisions once, in time order, and reads the totals after the last change of each day, so the cost is
/// the history plus the size of the universe per day. Pure: the data layer reads the revisions, and no text is looked at (R-13, A.13).
/// </summary>
public static class DailyCounts
{
    /// <summary>
    /// The whole universe (F-81): story words (documents of types with the <see cref="ManuscriptRole.Text"/> role), plan words (every other
    /// document), all words, documents, then a column per node type that ever had a node with how many it had.
    /// </summary>
    public static DailyTable Universe(
        IReadOnlyList<StatisticsType> types, IReadOnlyDictionary<Guid, Guid> typeOfNode,
        IReadOnlyList<NodeChange> nodeChanges, IReadOnlyList<DocumentChange> documentChanges, TimeZoneInfo zone)
    {
        var typeById = types.ToDictionary(t => t.Id);
        var counted = types.Where(t => !t.IsRoot && !t.HasDocument).ToList();
        var seen = new HashSet<Guid>();
        var rows = new List<(DateOnly Day, DateTime At, int[] Fixed, Dictionary<Guid, int> Types)>();

        Replay(nodeChanges, documentChanges, zone, (day, at, nodes, words) =>
        {
            var story = 0;
            var plan = 0;
            var documents = 0;
            var perType = new Dictionary<Guid, int>();
            foreach (var (nodeId, _) in nodes)
            {
                if (!typeOfNode.TryGetValue(nodeId, out var typeId) || !typeById.TryGetValue(typeId, out var type) || type.IsRoot)
                {
                    continue;
                }

                if (type.HasDocument)
                {
                    documents++;
                    var w = words.GetValueOrDefault(nodeId);
                    if (type.Role == ManuscriptRole.Text)
                    {
                        story += w;
                    }
                    else
                    {
                        plan += w;
                    }
                }
                else
                {
                    perType[typeId] = perType.GetValueOrDefault(typeId) + 1;
                    seen.Add(typeId);
                }
            }

            rows.Add((day, at, [story, plan, story + plan, documents], perType));
        });

        var columns = counted.Where(t => seen.Contains(t.Id)).ToList();
        return new DailyTable(
            ["Story words", "Plan words", "Total words", "Documents", .. columns.Select(t => t.PluralName)],
            [.. rows.Select(r => new DailyRow(r.Day, r.At, [.. r.Fixed, .. columns.Select(t => r.Types.GetValueOrDefault(t.Id))]))])
        {
            Kinds = [DailyColumnKind.Words, DailyColumnKind.Words, DailyColumnKind.Words, DailyColumnKind.Count, .. columns.Select(_ => DailyColumnKind.Count)],
            TypeIds = [null, null, null, null, .. columns.Select(t => (Guid?)t.Id)],
        };
    }

    /// <summary>
    /// One element (F-18.2): a column for each element directly inside it, with the story words below that element, then "Documents of its own"
    /// (story text sitting directly in it) and "Total story words". A child that is gone by a later day still has its column, with 0.
    /// </summary>
    public static DailyTable Element(
        Guid elementId, IReadOnlyList<StatisticsType> types, IReadOnlyDictionary<Guid, Guid> typeOfNode, IReadOnlyDictionary<Guid, string> names,
        IReadOnlyList<NodeChange> nodeChanges, IReadOnlyList<DocumentChange> documentChanges, TimeZoneInfo zone)
    {
        var typeById = types.ToDictionary(t => t.Id);
        var childColumns = new List<Guid>();
        var rows = new List<(DateOnly Day, DateTime At, Dictionary<Guid, int> Children, int Own, int Total)>();

        Replay(nodeChanges, documentChanges, zone, (day, at, nodes, words) =>
        {
            var perChild = new Dictionary<Guid, int>();
            var own = 0;
            var total = 0;
            foreach (var (nodeId, parent) in nodes)
            {
                if (!typeOfNode.TryGetValue(nodeId, out var typeId) || !typeById.TryGetValue(typeId, out var type)
                    || !type.HasDocument || type.Role != ManuscriptRole.Text)
                {
                    continue;
                }

                // The element's child this text is inside (or the element itself), by walking up the parents.
                Guid? child = null;
                var at2 = parent;
                var inside = false;
                for (var depth = 0; at2 is { } p && depth < 10_000; depth++)
                {
                    if (p == elementId)
                    {
                        inside = true;
                        break;
                    }

                    child = p;
                    at2 = nodes.TryGetValue(p, out var up) ? up : null;
                }

                if (!inside)
                {
                    continue;
                }

                var w = words.GetValueOrDefault(nodeId);
                total += w;
                if (child is { } c)
                {
                    perChild[c] = perChild.GetValueOrDefault(c) + w;
                    if (!childColumns.Contains(c))
                    {
                        childColumns.Add(c);
                    }
                }
                else
                {
                    own += w;
                }
            }

            rows.Add((day, at, perChild, own, total));
        });

        var headers = Unique([.. childColumns.Select(c => names.GetValueOrDefault(c, "(unnamed)"))]);
        return new DailyTable(
            [.. headers, "Documents of its own", "Total story words"],
            [.. rows.Select(r => new DailyRow(r.Day, r.At, [.. childColumns.Select(c => r.Children.GetValueOrDefault(c)), r.Own, r.Total]))])
        {
            Kinds = [.. Enumerable.Repeat(DailyColumnKind.Words, childColumns.Count + 2)],
            TypeIds = [.. childColumns.Select(c => typeOfNode.TryGetValue(c, out var t) ? (Guid?)t : null), null, null],
        };
    }

    /// <summary>Two columns with the same name get "(2)", "(3)" so a spreadsheet can tell them apart.</summary>
    private static List<string> Unique(List<string> names)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < names.Count; i++)
        {
            var n = seen.GetValueOrDefault(names[i]) + 1;
            seen[names[i]] = n;
            if (n > 1)
            {
                names[i] = $"{names[i]} ({n})";
            }
        }

        return names;
    }

    /// <summary>
    /// Applies the revisions in time order and calls <paramref name="atEndOfDay"/> after the last change of each local day with the live nodes
    /// (node to parent) and each document node's words as they stood then.
    /// </summary>
    private static void Replay(
        IReadOnlyList<NodeChange> nodeChanges, IReadOnlyList<DocumentChange> documentChanges, TimeZoneInfo zone,
        Action<DateOnly, DateTime, Dictionary<Guid, Guid?>, Dictionary<Guid, int>> atEndOfDay)
    {
        var events = nodeChanges.Select(c => (c.At, Node: (NodeChange?)c, Doc: (DocumentChange?)null))
            .Concat(documentChanges.Select(c => (c.At, Node: (NodeChange?)null, Doc: (DocumentChange?)c)))
            .OrderBy(e => e.At)
            .ToList();
        var nodes = new Dictionary<Guid, Guid?>();
        var words = new Dictionary<Guid, int>();

        for (var i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.Node is { } n)
            {
                if (n.Deleted)
                {
                    nodes.Remove(n.NodeId);
                }
                else
                {
                    nodes[n.NodeId] = n.ParentId;
                }
            }
            else if (e.Doc is { } d)
            {
                words[d.NodeId] = d.Words;
            }

            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(e.At, DateTimeKind.Utc), zone));
            var last = i == events.Count - 1
                || DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(events[i + 1].At, DateTimeKind.Utc), zone)) != day;
            if (last)
            {
                atEndOfDay(day, DateTime.SpecifyKind(e.At, DateTimeKind.Utc), nodes, words);
            }
        }
    }
}
