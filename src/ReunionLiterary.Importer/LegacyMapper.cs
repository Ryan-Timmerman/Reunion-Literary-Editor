using System.Globalization;
using System.Text.RegularExpressions;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Importer.Legacy;

namespace ReunionLiterary.Importer;

/// <summary>A legacy universe mapped to a <see cref="HistoryImport"/>, with what the report needs.</summary>
/// <param name="Import">What <see cref="ImportService"/> writes.</param>
/// <param name="Documents">For each document node key, its <c>documentsId</c> and the raw legacy HTML of each revision, oldest first.</param>
/// <param name="Warnings">Everything skipped, changed or unmappable. Names keys and legacy IDs only, never content (A.13 rule 8).</param>
/// <param name="TimesAdjusted">How many times were moved to keep chains increasing and children after their parents.</param>
public sealed record LegacyMapping(
    HistoryImport Import,
    IReadOnlyDictionary<string, MappedDocument> Documents,
    IReadOnlyList<string> Warnings,
    int TimesAdjusted);

/// <summary>A document node's legacy ID and raw revisions, for the word-count check.</summary>
public sealed record MappedDocument(long DocumentsId, string TypeSystemKey, IReadOnlyList<string> RawHtml);

/// <summary>
/// Maps TRWEdit3's tables to the new model (Appendix B.3, B.4). Pure: reads nothing and writes nothing.
/// </summary>
/// <remarks>
/// Besides B.4, the mapping makes the history one the services could have written:
/// <list type="bullet">
/// <item><b>Times</b> are UTC and truncated; within each chain they strictly increase, and nothing is
/// older than the node it's under (its parent, its owner, the node a reference links). A time that breaks
/// this is moved forward just enough, and counted in <see cref="LegacyMapping.TimesAdjusted"/>.</item>
/// <item><b>Deletes cascade</b> as A.4 "Delete node" does: when a node is deleted, its live children that
/// have no later revisions are deleted at the same time (so undelete restores them together). A live node
/// whose parent is still deleted at the end is deleted too, with a warning.</item>
/// <item><b>Story text:</b> every live scene ends with exactly one live Story Text (its child rule is 1/1).
/// A missing one is created empty; extra ones become Planning Documents. Both are warnings.</item>
/// <item><b>References</b> end when either node is deleted, as the services do.</item>
/// </list>
/// </remarks>
public static partial class LegacyMapper
{
    private const string Universe = UniverseStructure.UniverseSystemKey;

    private static readonly Dictionary<string, string> s_typeColorKeys = new(StringComparer.Ordinal)
    {
        ["Series"] = "series",
        ["Book"] = "book",
        ["Chapter"] = "chapter",
        ["Scene"] = "scene",
        ["Concept"] = "concept",
        ["Person"] = "person",
        ["Place"] = "place",
        ["Item"] = "item",
        ["Faction"] = "faction",
        ["Event"] = "event",
    };

    /// <summary>
    /// Maps <paramref name="legacy"/> to a universe named <paramref name="universeName"/>. The clock is only
    /// used for the creation time of an empty file, which has no times of its own.
    /// </summary>
    public static LegacyMapping Map(LegacyUniverse legacy, string universeName, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(universeName);
        ArgumentNullException.ThrowIfNull(clock);
        return new Mapper(legacy, clock).Run(universeName);
    }

    internal static string Key(LegacyTable table, long logicalId) =>
        string.Create(CultureInfo.InvariantCulture, $"{LegacyFile.TableName(table)}:{logicalId}");

    internal static string DocumentKey(long documentsId) => string.Create(CultureInfo.InvariantCulture, $"documents:{documentsId}");

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex ColorHex();

    /// <summary>A node being built. Revisions stay mutable until the end, when they become an <see cref="ImportedNode"/>.</summary>
    private sealed class WorkNode
    {
        public required string Key { get; init; }
        public required string TypeKey { get; set; }

        /// <summary>Depth in the legacy hierarchy, so parents are always handled before children.</summary>
        public required int Level { get; init; }

        /// <summary>Sorts siblings: legacy sort value, then table, then logical ID (B.4 step 5).</summary>
        public required (int Rank, long Sort, int Table, long Id) Order { get; init; }

        public List<ImportedNodeRevision> Revisions { get; } = [];
        public List<ImportedDocumentRevision> Documents { get; } = [];

        public DateTime CreatedAt => Revisions[0].ValidFrom;
        public ImportedNodeRevision Final => Revisions[^1];

        /// <summary>The revision in effect at <paramref name="time"/>, or null before the node existed.</summary>
        public ImportedNodeRevision? At(DateTime time) => Revisions.LastOrDefault(r => r.ValidFrom <= time);

        public bool IsDeletedAt(DateTime time) => At(time) is not { IsDeleted: false };

        /// <summary>The first time after <paramref name="time"/> at which the node becomes deleted, if any.</summary>
        public DateTime? DeletedAfter(DateTime time) => Revisions.FirstOrDefault(r => r.ValidFrom > time && r.IsDeleted)?.ValidFrom;
    }

    private sealed class Mapper(LegacyUniverse legacy, TimeProvider clock)
    {
        private readonly Dictionary<string, WorkNode> _nodes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, MappedDocument> _documents = new(StringComparer.Ordinal);
        private readonly List<string> _warnings = [];
        private readonly List<ImportedReference> _references = [];
        private UniverseStructure _structure = BuiltInTemplates.TrwEdit3Classic.Structure;
        private DateTime _createdAt;
        private int _timesAdjusted;

        public LegacyMapping Run(string universeName)
        {
            _structure = BuildStructure();
            _createdAt = EarliestTime();
            MapObjects();
            MapDocuments();
            CascadeDeletes();
            DeleteOrphans();
            FixStoryTexts();
            MapReferences(
                "crossReference",
                legacy.CrossReferences.Select(r => (r.Id, Source: DocumentKey(r.DocumentsId), Target: TargetKey(r), r.EditTime, r.Active)),
                "crossReferences");
            MapReferences(
                "appearsIn",
                legacy.ConceptBookLinks.Select(r => (r.Id, Source: Key(LegacyTable.Concepts, r.ConceptsId), Target: (string?)Key(LegacyTable.Books, r.BooksId), r.EditTime, r.Active)),
                "conceptBookLink");

            var nodes = AssignSortKeys();
            var import = new HistoryImport(universeName, "", _structure, _createdAt, BuiltInTemplates.TrwEdit3ClassicId, nodes, _references);
            return new LegacyMapping(import, _documents, _warnings, _timesAdjusted);
        }

        private void Warn(string message) => _warnings.Add(message);

        /// <summary>The Classic template (B.4 step 1) with the file's colors, palette and protection flag.</summary>
        private UniverseStructure BuildStructure()
        {
            var classic = BuiltInTemplates.TrwEdit3Classic.Structure;
            var styles = legacy.AppStyles;
            string? ValidColor(string styleKey)
            {
                if (!styles.TryGetValue(styleKey, out var value))
                {
                    return null;
                }

                if (ColorHex().IsMatch(value))
                {
                    return value;
                }

                Warn($"appStyles {styleKey} isn't a #RRGGBB or #AARRGGBB color; the template's color is kept.");
                return null;
            }

            var colorBySystemKey = s_typeColorKeys
                .Select(p => (SystemKey: p.Value, Color: ValidColor(p.Key)))
                .Where(p => p.Color is not null)
                .ToDictionary(p => p.SystemKey, p => p.Color!, StringComparer.Ordinal);
            var nodeTypes = classic.NodeTypes
                .Select(t => t.SystemKey is { } key && colorBySystemKey.TryGetValue(key, out var color) ? t with { ColorHex = color } : t)
                .ToList();

            var palette = classic.TagPalette.ToArray();
            for (var slot = 0; slot < palette.Length; slot++)
            {
                if (ValidColor(string.Create(CultureInfo.InvariantCulture, $"TagCategory{slot}")) is { } color)
                {
                    palette[slot] = color;
                }
            }

            var settings = new Dictionary<string, string>(classic.Settings, StringComparer.Ordinal)
            {
                [UniverseSettingKeys.IsProtected] = legacy.DbInfo.GetValueOrDefault("beCareful") is "1" or "true" or "True" ? "true" : "false",
            };
            return classic with { NodeTypes = nodeTypes, TagPalette = palette, Settings = settings };
        }

        /// <summary>The universe's creation time: the oldest time in the file (B.4 step 1).</summary>
        private DateTime EarliestTime()
        {
            var times = legacy.Objects.Select(o => o.EditTime)
                .Concat(legacy.DocMaps.Select(m => m.EditTime))
                .Concat(legacy.Documents.Select(d => d.EditTime))
                .Concat(legacy.VersionTags.Select(t => t.EditTime))
                .Concat(legacy.CrossReferences.Select(r => r.EditTime))
                .Concat(legacy.ConceptBookLinks.Select(l => l.EditTime))
                .ToList();
            return times.Count > 0 ? times.Min() : UtcTime.Now(clock);
        }

        /// <summary>
        /// The next time in a chain: the legacy time, but not before <paramref name="floor"/> and
        /// strictly after <paramref name="previous"/>.
        /// </summary>
        private DateTime ChainTime(DateTime legacyTime, DateTime floor, DateTime? previous)
        {
            var time = UtcTime.NextValidFrom(previous, legacyTime > floor ? legacyTime : floor);
            if (time != legacyTime)
            {
                _timesAdjusted++;
            }

            return time;
        }

        private Tag DefaultTag(string systemKey) => _structure.NodeTypes.First(t => t.SystemKey == systemKey).DefaultTag;

        private string DefaultName(string systemKey) => _structure.NodeTypes.First(t => t.SystemKey == systemKey).DefaultNewName;

        private Tag DecodeTag(LegacyObjectRow row)
        {
            try
            {
                return Tag.FromLegacy(row.Tag);
            }
            catch (ArgumentException)
            {
                Warn($"{Key(row.Table, row.LogicalId)} row {row.Id} has an invalid tag {row.Tag}; the default tag is used.");
                return DefaultTag(TypeKey(row));
            }
        }

        /// <summary>B.3: the node type by table, and for concepts by <c>conceptType</c> (4 is Faction, 5 is Event).</summary>
        private static string TypeKey(LegacyObjectRow row) => row.Table switch
        {
            LegacyTable.Series => "series",
            LegacyTable.Books => "book",
            LegacyTable.Chapters => "chapter",
            LegacyTable.Scenes => "scene",
            LegacyTable.Scratchpads => "topic",
            LegacyTable.Concepts => row.ConceptType switch
            {
                1 => "person",
                2 => "place",
                3 => "item",
                4 => "faction",
                5 => "event",
                _ => "concept",
            },
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };

        private static string? ParentKey(LegacyObjectRow row) => row.Table switch
        {
            LegacyTable.Books or LegacyTable.Chapters or LegacyTable.Scenes when row.ParentId is null => "",
            LegacyTable.Books => Key(LegacyTable.Series, row.ParentId!.Value),
            LegacyTable.Chapters => Key(LegacyTable.Books, row.ParentId!.Value),
            LegacyTable.Scenes => Key(LegacyTable.Chapters, row.ParentId!.Value),
            _ => null,
        };

        private static int Level(LegacyTable table) => table switch
        {
            LegacyTable.Books => 1,
            LegacyTable.Chapters => 2,
            LegacyTable.Scenes => 3,
            _ => 0,
        };

        /// <summary>Series, books, chapters, scenes, concepts and scratchpads (B.4 steps 2–4), parents first.</summary>
        private void MapObjects()
        {
            var objects = legacy.Objects
                .GroupBy(o => (o.Table, o.LogicalId))
                .OrderBy(g => Level(g.Key.Table)).ThenBy(g => g.Key.Table).ThenBy(g => g.Key.LogicalId);
            foreach (var group in objects)
            {
                var rows = group.OrderBy(r => r.Id).ToList();
                var key = Key(group.Key.Table, group.Key.LogicalId);
                var latest = rows[^1];
                if (group.Key.Table == LegacyTable.Concepts)
                {
                    if (rows.Select(r => r.ConceptType).Distinct().Count() > 1)
                    {
                        Warn($"{key} changed its concept type over time; it's imported with its latest type, {TypeKey(latest)}.");
                    }

                    if (latest.ConceptType is < 0 or > 5)
                    {
                        Warn($"{key} has an unknown concept type {latest.ConceptType}; it's imported as a Concept.");
                    }
                }

                var missingParent = rows.Select(ParentKey).FirstOrDefault(p => p is not null && !_nodes.ContainsKey(p));
                if (missingParent is not null)
                {
                    Warn(missingParent.Length == 0
                        ? $"{key} has no parent; it's skipped with everything under it."
                        : $"{key} is under {missingParent}, which wasn't imported; it's skipped with everything under it.");
                    continue;
                }

                var node = new WorkNode
                {
                    Key = key,
                    TypeKey = TypeKey(latest),
                    Level = Level(group.Key.Table),
                    Order = (0, latest.Sort, (int)group.Key.Table, group.Key.LogicalId),
                };
                DateTime? previous = null;
                foreach (var row in rows)
                {
                    var parentKey = ParentKey(row);
                    var floor = parentKey is null ? _createdAt : _nodes[parentKey].CreatedAt;
                    var time = ChainTime(row.EditTime, floor, previous);
                    node.Revisions.Add(new ImportedNodeRevision(time, parentKey, row.Name, row.Description, DecodeTag(row), IsDeleted: !row.Active));
                    previous = time;
                }

                _nodes.Add(key, node);
            }
        }

        /// <summary>
        /// One Story Text or Planning Document node per <c>documentsId</c> (B.3 docMap rows), with its
        /// document revisions and their labels (B.4 step 6).
        /// </summary>
        private void MapDocuments()
        {
            var contents = legacy.Documents.GroupBy(d => d.DocumentsId).ToDictionary(g => g.Key, g => g.OrderBy(d => d.Id).ToList());
            var labels = legacy.VersionTags.GroupBy(t => t.DocumentRowId).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Id).ToList());
            var mappedRevisionRows = new HashSet<long>();

            foreach (var group in legacy.DocMaps.GroupBy(m => m.DocumentsId).OrderBy(g => g.Key))
            {
                var documentsId = group.Key;
                var key = DocumentKey(documentsId);
                var allRows = group.OrderBy(m => m.Id).ToList();
                var owner = (allRows[0].Owner, allRows[0].OwnerId);
                var rows = allRows.Where(m => (m.Owner, m.OwnerId) == owner).ToList();
                if (rows.Count != allRows.Count)
                {
                    Warn($"{key} is mapped to more than one owner; only its first owner, {Key(owner.Owner, owner.OwnerId)}, is kept.");
                }

                var ownerKey = Key(owner.Owner, owner.OwnerId);
                if (!_nodes.TryGetValue(ownerKey, out var ownerNode))
                {
                    Warn($"{key} belongs to {ownerKey}, which wasn't imported; the document is skipped.");
                    continue;
                }

                var latest = rows[^1];
                var typeKey = latest.Purpose == 0 && owner.Owner == LegacyTable.Scenes ? "storyText" : "planningDocument";
                if (latest.Purpose == 0 && owner.Owner != LegacyTable.Scenes)
                {
                    Warn($"{key} is a story text under {ownerKey}, which isn't a scene; it's imported as a Planning Document.");
                }

                if (rows.Select(r => r.Purpose == 0).Distinct().Count() > 1)
                {
                    Warn($"{key} changed between story text and planning document over time; it's imported as its latest kind.");
                }

                var revisions = contents.GetValueOrDefault(documentsId) ?? [];
                if (revisions.Count == 0)
                {
                    Warn($"{key} has no saved content; it's imported with an empty document.");
                }

                var node = new WorkNode
                {
                    Key = key,
                    TypeKey = typeKey,
                    Level = ownerNode.Level + 1,
                    Order = (0, latest.Sort, 10 + (int)owner.Owner, documentsId),
                };

                // The node exists from its first docMap row or its first content, whichever is older.
                DateTime? previous = null;
                for (var i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    var legacyTime = i == 0 && revisions.Count > 0 && revisions[0].EditTime < row.EditTime ? revisions[0].EditTime : row.EditTime;
                    var time = ChainTime(legacyTime, ownerNode.CreatedAt, previous);
                    node.Revisions.Add(new ImportedNodeRevision(time, ownerKey, row.DocName, "", DefaultTag(typeKey), IsDeleted: !row.Active));
                    previous = time;
                }

                previous = null;
                foreach (var revision in revisions)
                {
                    var time = ChainTime(revision.EditTime, node.CreatedAt, previous);
                    node.Documents.Add(new ImportedDocumentRevision(time, revision.Html, Labels(revision.Id, time, labels)));
                    mappedRevisionRows.Add(revision.Id);
                    previous = time;
                }

                _nodes.Add(key, node);
                _documents.Add(key, new MappedDocument(documentsId, typeKey, [.. revisions.Select(r => r.Html)]));
            }

            var orphans = legacy.Documents.Select(d => d.DocumentsId).Distinct().Count(id => !_documents.ContainsKey(DocumentKey(id)));
            if (orphans > 0)
            {
                Warn($"{orphans} document(s) have content but no owner (no docMap row, or a skipped owner); they aren't imported.");
            }

            var orphanLabels = legacy.VersionTags.Count(t => !mappedRevisionRows.Contains(t.DocumentRowId));
            if (orphanLabels > 0)
            {
                Warn($"{orphanLabels} docVersionTags row(s) name a document revision that wasn't imported; they're skipped.");
            }
        }

        /// <summary>
        /// A revision's label history: each row sets its text, and an inactive row or an empty text removes
        /// it (the latest row per revision wins, B.3). Repeats of the current state are dropped.
        /// </summary>
        private List<ImportedLabelChange> Labels(long revisionRow, DateTime revisionTime, Dictionary<long, List<LegacyVersionTagRow>> labels)
        {
            var changes = new List<ImportedLabelChange>();
            string? current = null;
            DateTime? previous = null;
            foreach (var row in labels.GetValueOrDefault(revisionRow) ?? [])
            {
                var text = row.Active && !string.IsNullOrWhiteSpace(row.Text) ? row.Text : null;
                if (text == current)
                {
                    continue;
                }

                var time = ChainTime(row.EditTime, revisionTime, previous);
                changes.Add(new ImportedLabelChange(time, text));
                current = text;
                previous = time;
            }

            return changes;
        }

        /// <summary>
        /// A.4 "Delete node" deletes a whole subtree at one time. When a node is deleted, each child that is
        /// live under it then, and has no later revision, is deleted at the same time. Parents come first, so
        /// the cascade reaches grandchildren.
        /// </summary>
        private void CascadeDeletes()
        {
            var children = _nodes.Values
                .SelectMany(n => n.Revisions.Where(r => r.ParentKey is not null).Select(r => (Parent: r.ParentKey!, Child: n)))
                .Distinct()
                .ToLookup(p => p.Parent, p => p.Child);

            foreach (var node in _nodes.Values.OrderBy(n => n.Level))
            {
                for (var i = 0; i < node.Revisions.Count; i++)
                {
                    if (!node.Revisions[i].IsDeleted || (i > 0 && node.Revisions[i - 1].IsDeleted))
                    {
                        continue;
                    }

                    var deletedAt = node.Revisions[i].ValidFrom;
                    foreach (var child in children[node.Key])
                    {
                        if (child.At(deletedAt) is not { IsDeleted: false } live || live.ParentKey != node.Key || child.Final.ValidFrom > deletedAt)
                        {
                            continue;
                        }

                        if (child.Final.ValidFrom == deletedAt)
                        {
                            child.Revisions[^1] = child.Final with { IsDeleted = true };
                        }
                        else
                        {
                            child.Revisions.Add(live with { ValidFrom = deletedAt, IsDeleted = true });
                        }
                    }
                }
            }
        }

        /// <summary>A live node can't stay under a deleted parent (it would be unreachable); it's deleted too.</summary>
        private void DeleteOrphans()
        {
            foreach (var node in _nodes.Values.OrderBy(n => n.Level))
            {
                if (node.Final.IsDeleted || node.Final.ParentKey is not { } parentKey || !_nodes[parentKey].Final.IsDeleted)
                {
                    continue;
                }

                var parentDeletedAt = _nodes[parentKey].Final.ValidFrom;
                var time = UtcTime.NextValidFrom(node.Final.ValidFrom, parentDeletedAt);
                node.Revisions.Add(node.Final with { ValidFrom = time, IsDeleted = true });
                _timesAdjusted += time == parentDeletedAt ? 0 : 1;
                Warn($"{node.Key} was still live under the deleted {parentKey}; it's deleted too.");
            }
        }

        /// <summary>Every live scene needs exactly one live Story Text (the Classic rule is 1/1, auto-create).</summary>
        private void FixStoryTexts()
        {
            var liveStoryTexts = _nodes.Values
                .Where(n => n.TypeKey == "storyText" && !n.Final.IsDeleted)
                .ToLookup(n => n.Final.ParentKey!);
            foreach (var scene in _nodes.Values.Where(n => n.TypeKey == "scene" && !n.Final.IsDeleted).ToList())
            {
                var storyTexts = liveStoryTexts[scene.Key].OrderBy(n => n.CreatedAt).ToList();
                if (storyTexts.Count == 0)
                {
                    var key = scene.Key + ":storyText";
                    var storyText = new WorkNode { Key = key, TypeKey = "storyText", Level = scene.Level + 1, Order = (-1, 0, 0, 0) };
                    storyText.Revisions.Add(new ImportedNodeRevision(scene.CreatedAt, scene.Key, DefaultName("storyText"), "", DefaultTag("storyText"), IsDeleted: false));
                    _nodes.Add(key, storyText);
                    _documents.Add(key, new MappedDocument(-1, "storyText", []));
                    Warn($"{scene.Key} has no story text; an empty one is created.");
                }

                foreach (var extra in storyTexts.Take(storyTexts.Count - 1))
                {
                    extra.TypeKey = "planningDocument";
                    _documents[extra.Key] = _documents[extra.Key] with { TypeSystemKey = "planningDocument" };
                    Warn($"{scene.Key} has more than one story text; {extra.Key} is imported as a Planning Document.");
                }
            }
        }

        private static string? TargetKey(LegacyCrossReferenceRow row) => row.Target switch
        {
            null => null,
            { IsDocument: true } t => DocumentKey(t.LogicalId),
            { } t => Key(t.Table, t.LogicalId),
        };

        /// <summary>
        /// B.4 step 7: each (source, target) pair's rows, in ID order, turn the link on and off; each on/off
        /// span becomes one lifetime. A lifetime starts no earlier than both nodes and ends when either is deleted.
        /// </summary>
        private void MapReferences(
            string typeKey, IEnumerable<(long Id, string Source, string? Target, DateTime EditTime, bool Active)> rows, string table)
        {
            int noTarget = 0, unknownNode = 0, whileDeleted = 0;
            foreach (var pair in rows.GroupBy(r => (r.Source, r.Target)))
            {
                var (sourceKey, targetKey) = pair.Key;
                if (targetKey is null)
                {
                    noTarget += pair.Count();
                    continue;
                }

                if (!_nodes.TryGetValue(sourceKey, out var source) || !_nodes.TryGetValue(targetKey, out var target))
                {
                    unknownNode += pair.Count();
                    continue;
                }

                // Replay the flags into spans of legacy time.
                var spans = new List<(DateTime From, DateTime? To)>();
                DateTime? openedAt = null;
                foreach (var row in pair.OrderBy(r => r.Id))
                {
                    if (row.Active && openedAt is null)
                    {
                        openedAt = row.EditTime;
                    }
                    else if (!row.Active && openedAt is { } from)
                    {
                        spans.Add((from, row.EditTime));
                        openedAt = null;
                    }
                }

                if (openedAt is { } stillOpen)
                {
                    spans.Add((stillOpen, null));
                }

                var floor = source.CreatedAt > target.CreatedAt ? source.CreatedAt : target.CreatedAt;
                DateTime? previousEnd = null;
                foreach (var (legacyFrom, legacyTo) in spans)
                {
                    var from = ChainTime(legacyFrom, previousEnd is { } e && e > floor ? e : floor, previous: null);
                    if (source.IsDeletedAt(from) || target.IsDeletedAt(from))
                    {
                        whileDeleted++;
                        continue;
                    }

                    var deletedAt = new[] { source.DeletedAfter(from), target.DeletedAfter(from) }.Where(d => d is not null).Min();
                    DateTime? to = legacyTo is { } t ? UtcTime.NextValidFrom(from, t) : null;
                    if (deletedAt is { } d && (to is null || d < to))
                    {
                        to = d;
                    }

                    _references.Add(new ImportedReference(sourceKey, targetKey, typeKey, from, to));
                    previousEnd = to;
                    if (to is null)
                    {
                        break;
                    }
                }
            }

            if (noTarget > 0)
            {
                Warn($"{noTarget} {table} row(s) name no target, or more than one; they're skipped.");
            }

            if (unknownNode > 0)
            {
                Warn($"{unknownNode} {table} row(s) link an object or document that wasn't imported; they're skipped.");
            }

            if (whileDeleted > 0)
            {
                Warn($"{whileDeleted} {table} link(s) start while one of their nodes is deleted; they're skipped.");
            }
        }

        /// <summary>B.4 step 5: siblings under their final parent, by legacy order, get evenly spaced keys.</summary>
        private List<ImportedNode> AssignSortKeys()
        {
            var sorts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var siblings in _nodes.Values.GroupBy(n => n.Final.ParentKey ?? Universe))
            {
                var ordered = siblings.OrderBy(n => n.Order).ToList();
                var keys = Core.Ordering.SortKey.ManyBetween(null, null, ordered.Count);
                for (var i = 0; i < ordered.Count; i++)
                {
                    sorts[ordered[i].Key] = keys[i];
                }
            }

            return [.. _nodes.Values
                .OrderBy(n => n.Level).ThenBy(n => n.Key, StringComparer.Ordinal)
                .Select(n => new ImportedNode(n.Key, n.TypeKey, sorts[n.Key], [.. n.Revisions], [.. n.Documents]))];
        }
    }
}
