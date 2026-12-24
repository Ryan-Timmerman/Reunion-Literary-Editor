using System.Text.RegularExpressions;

namespace ReunionLiterary.Core.Structures;

// The records below are deliberately all nullable, and their choices are strings rather than enums: they hold what an agent sent,
// so a missing or wrong value has to arrive at Build() and be reported with everything else, not stop at deserialization.
// (The source generator also ignores property initializers on init properties, so "omitted" always means null.)

/// <summary>
/// A smaller, safer form of <see cref="UniverseStructure"/> that an agent designs (W-14.12): no system keys, root type, palette,
/// settings or sort numbers. <see cref="Build"/> turns it into a structure and reports every problem at once.
/// </summary>
public sealed partial record StructureBlueprint
{
    public const int MaxViews = 12;
    public const int MaxItemTypes = 60;
    public const int MaxContains = 300;
    public const int MaxLinkTypes = 40;
    public const int MaxPairs = 300;
    public const int MaxNameLength = 100;
    public const int MaxDescriptionLength = 2000;

    private const string PlanningDocumentKey = "planningDocument";
    private const string CrossReferenceKey = "crossReference";

    /// <summary>Keys of the parts every structure already has, so a blueprint can't define them.</summary>
    public static IReadOnlyList<string> ReservedKeys { get; } = [UniverseStructure.UniverseSystemKey, PlanningDocumentKey, CrossReferenceKey];

    /// <summary>Issue codes of the checks only blueprints get; the rest come from <see cref="StructureValidator.Codes"/>.</summary>
    public static class Codes
    {
        public const string BadKey = "bad-key";
        public const string ReservedKey = "reserved-key";
        public const string TooLong = "too-long";
        public const string TooMany = "too-many";
        public const string BadValue = "bad-value";
        public const string MissingEntry = "missing-entry";
    }

    public string? Name { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<ViewBlueprint?>? Views { get; init; }
    public IReadOnlyList<ItemTypeBlueprint?>? ItemTypes { get; init; }
    public IReadOnlyList<ContainmentBlueprint?>? Contains { get; init; }
    public IReadOnlyList<LinkTypeBlueprint?>? LinkTypes { get; init; }

    /// <summary>False leaves planning documents off the universe itself (TRWEdit3 Classic does). Null means true.</summary>
    public bool? UniversePlanningDocuments { get; init; }

    /// <summary>
    /// Makes the structure: the Blank template's root, planning documents, cross-reference, palette and settings, plus what the
    /// blueprint describes. Never throws on bad input.
    /// </summary>
    public BlueprintBuildResult Build()
    {
        var builder = new Builder();
        var structure = builder.Build(this);
        var issues = builder.Issues;
        return new BlueprintBuildResult(issues.Any(i => i.Severity == IssueSeverity.Error) ? null : structure, issues);
    }

    /// <summary>
    /// The blueprint of an existing structure, to start a design from. System keys, icons, tags, colors of rules and links,
    /// min/max other than "one automatic child", palette and settings have no place in a blueprint and are left out.
    /// </summary>
    public static StructureBlueprint FromStructure(UniverseStructure structure, string name, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(structure);

        var root = structure.NodeTypes.FirstOrDefault(t => t.SystemKey == UniverseStructure.UniverseSystemKey)?.Key;
        var planning = structure.NodeTypes.FirstOrDefault(t => t.SystemKey == PlanningDocumentKey)?.Key;
        var cross = structure.ReferenceTypes.FirstOrDefault(t => t.SystemKey == CrossReferenceKey)?.Key;
        var types = structure.NodeTypes.Where(t => t.Key != root && t.Key != planning).OrderBy(t => t.SortOrder).ToList();
        // Universe-level references are written with the reserved key, whatever the root is called in this structure.
        string? Named(string? key) => key is not null && key == root ? UniverseStructure.UniverseSystemKey : key;

        bool CrossReferences(string key) => structure.ReferenceRules.Any(r =>
            r.ReferenceTypeKey == cross && r.TargetTypeKey is null && (r.SourceTypeKey is null || r.SourceTypeKey == key));

        var viewed = types.Where(t => t.ViewKey is not null).Select(t => t.Key).ToHashSet(StringComparer.Ordinal);

        // Build() adds the plain rule under the universe for every type in a view, so only a different one needs writing.
        bool IsImplied(ChildRuleDefinition r) =>
            r.ParentKey == root && viewed.Contains(r.ChildKey)
            && r is { ChildDisplay: ChildDisplay.Nested, Ordering: ChildOrdering.Manual, CreateLabel: null, AutoCreate: false };

        return new StructureBlueprint
        {
            Name = name,
            Description = description,
            Views =
            [
                .. structure.Views.OrderBy(v => v.SortOrder).Select(v => new ViewBlueprint
                {
                    Key = v.Key, Name = v.Name, Kind = Text(v.Kind), FilterLinkType = v.FilterReferenceTypeKey,
                }),
            ],
            ItemTypes =
            [
                .. types.Select(t => new ItemTypeBlueprint
                {
                    Key = t.Key,
                    Name = t.Name,
                    Plural = t.PluralName,
                    View = t.ViewKey,
                    HasDocument = t.HasDocument,
                    Dates = Text(t.DateMode),
                    ManuscriptRole = Text(t.ManuscriptRole),
                    Color = t.ColorHex,
                    NewName = t.DefaultNewName == $"New {t.Name}" ? null : t.DefaultNewName,
                    CrossReferences = t.HasDocument && !CrossReferences(t.Key) ? false : null,
                }),
            ],
            Contains =
            [
                .. structure.ChildRules.Where(r => r.ChildKey != planning && r.ParentKey != planning && !IsImplied(r))
                    .Select(r => new ContainmentBlueprint
                    {
                        Parent = Named(r.ParentKey),
                        Child = r.ChildKey,
                        Show = Text(r.ChildDisplay),
                        Order = Text(r.Ordering),
                        CreateAutomatically = r.AutoCreate && r.Min > 0,
                        CreateLabel = r.CreateLabel,
                    }),
            ],
            LinkTypes =
            [
                .. structure.ReferenceTypes.Where(t => t.Key != cross).Select(t => new LinkTypeBlueprint
                {
                    Key = t.Key,
                    Name = t.Name,
                    Forward = t.ForwardLabel,
                    Reverse = t.ReverseLabel,
                    Directional = t.IsDirectional,
                    Timed = t.IsTimed,
                    Pairs =
                    [
                        .. structure.ReferenceRules.Where(r => r.ReferenceTypeKey == t.Key)
                            .Select(r => new LinkPairBlueprint { From = r.SourceTypeKey, To = r.TargetTypeKey }),
                    ],
                }),
            ],
            UniversePlanningDocuments = structure.ChildRules.Any(r => r.ParentKey == root && r.ChildKey == planning) ? null : false,
        };
    }

    // The text form of each enum is its camelCase name, as in StructureJson.
    private static string Text<T>(T value)
        where T : struct, Enum
    {
        var name = value.ToString();
        return char.ToLowerInvariant(name[0]) + name[1..];
    }

    [GeneratedRegex(@"^[a-z][A-Za-z0-9]{0,49}\z")]
    private static partial Regex KeyRegex();

    private sealed class Builder
    {
        private bool _overLimit;

        public List<StructureIssue> Issues { get; } = [];

        private void Error(string code, string message) => Issues.Add(new(IssueSeverity.Error, code, message));

        public UniverseStructure? Build(StructureBlueprint blueprint)
        {
            var blank = BuiltInTemplates.Blank.Structure;
            var root = blank.NodeTypes.Single(t => t.SystemKey == UniverseStructure.UniverseSystemKey);
            var planning = blank.NodeTypes.Single(t => t.SystemKey == PlanningDocumentKey);
            var cross = blank.ReferenceTypes.Single(t => t.SystemKey == CrossReferenceKey);
            var planningRule = blank.ChildRules.Single(r => r.ChildKey == planning.Key);

            if (string.IsNullOrWhiteSpace(blueprint.Name))
            {
                Error(StructureValidator.Codes.MissingText, "The design has no name.");
            }

            CheckLength(blueprint.Name, MaxNameLength, "The design's name");
            CheckLength(blueprint.Description, MaxDescriptionLength, "The description");
            CheckCharacters(blueprint.Name, "", "The design's name");
            CheckCharacters(blueprint.Description, "\r\n\t", "The description");

            var views = new List<ViewDefinition>();
            foreach (var (view, label) in Entries(blueprint.Views, MaxViews, "views"))
            {
                if (Key(view.Key, label) is not { } key)
                {
                    continue;
                }

                views.Add(new ViewDefinition
                {
                    Key = key,
                    Name = Label(view.Name, $"The name of view '{key}'"),
                    SortOrder = views.Count + 1,
                    Kind = Choice(view.Kind, ViewKind.Tree, $"The kind of view '{key}'"),
                    FilterReferenceTypeKey = Reference(view.FilterLinkType, $"The filterLinkType of view '{key}'"),
                });
            }

            var types = new List<NodeTypeDefinition> { root, planning };
            var documentTypes = new List<string>();
            foreach (var (type, label) in Entries(blueprint.ItemTypes, MaxItemTypes, "item types"))
            {
                if (Key(type.Key, label) is not { } key)
                {
                    continue;
                }

                var name = Label(type.Name, $"The name of item type '{key}'");
                var newName = Label(type.NewName, $"The newName of item type '{key}'");
                var color = Label(type.Color, $"The color of item type '{key}'");
                var hasDocument = type.HasDocument ?? false;
                if (hasDocument && type.CrossReferences != false)
                {
                    documentTypes.Add(key);
                }

                types.Add(new NodeTypeDefinition
                {
                    Key = key,
                    Name = name,
                    PluralName = Label(type.Plural, $"The plural of item type '{key}'"),
                    DefaultNewName = newName.Length > 0 ? newName : $"New {name}",
                    HasDocument = hasDocument,
                    DateMode = Choice(type.Dates, NodeDateMode.None, $"The dates of item type '{key}'"),
                    ViewKey = Reference(type.View, $"The view of item type '{key}'"),
                    SortOrder = types.Count,
                    ColorHex = color.Length > 0 ? color : null,
                    ManuscriptRole = Choice(type.ManuscriptRole, ManuscriptRole.None, $"The manuscriptRole of item type '{key}'"),
                });
            }

            var rules = new List<ChildRuleDefinition>();
            foreach (var (contains, label) in Entries(blueprint.Contains, MaxContains, "contains rules"))
            {
                var parent = Endpoint(contains.Parent, $"The parent of {label}", allowUniverse: true, required: true);
                var child = Endpoint(contains.Child, $"The child of {label}", allowUniverse: false, required: true);
                var show = Choice(contains.Show, ChildDisplay.Nested, $"The show of {label}");
                var order = Choice(contains.Order, ChildOrdering.Manual, $"The order of {label}");
                var createLabel = Label(contains.CreateLabel, $"The createLabel of {label}");
                if (parent is null || child is null)
                {
                    continue;
                }

                var auto = contains.CreateAutomatically ?? false;
                rules.Add(new ChildRuleDefinition
                {
                    ParentKey = parent == UniverseStructure.UniverseSystemKey ? root.Key : parent,
                    ChildKey = child,
                    Min = auto ? 1 : 0,
                    Max = show == ChildDisplay.EditButton ? 1 : null,
                    AutoCreate = auto,
                    Ordering = order,
                    ChildDisplay = show,
                    CreateLabel = createLabel.Length > 0 ? createLabel : null,
                });
            }

            CheckViews(views, types);
            CheckUniverseRules(root.Key, types, rules);

            foreach (var type in types.Where(t => t.ViewKey is not null))
            {
                if (!rules.Any(r => r.ParentKey == root.Key && r.ChildKey == type.Key))
                {
                    rules.Add(new ChildRuleDefinition { ParentKey = root.Key, ChildKey = type.Key });
                }
            }

            if (blueprint.UniversePlanningDocuments != false)
            {
                rules.Add(planningRule);
            }

            foreach (var type in types.Skip(2).Where(t => !t.HasDocument))
            {
                rules.Add(planningRule with { ParentKey = type.Key });
            }

            var linkTypes = new List<ReferenceTypeDefinition> { cross };
            var linkRules = new List<ReferenceRuleDefinition> { new() { ReferenceTypeKey = cross.Key, SourceTypeKey = planning.Key } };
            linkRules.AddRange(documentTypes.Distinct(StringComparer.Ordinal)
                .Select(k => new ReferenceRuleDefinition { ReferenceTypeKey = cross.Key, SourceTypeKey = k }));

            // Pairs are limited over all link types together.
            var pairCount = blueprint.LinkTypes?.Take(MaxLinkTypes).Sum(t => (long)(t?.Pairs?.Count ?? 0)) ?? 0;
            if (pairCount > MaxPairs)
            {
                TooMany(MaxPairs, "link pairs", pairCount);
            }

            var pairsLeft = MaxPairs;
            foreach (var (link, label) in Entries(blueprint.LinkTypes, MaxLinkTypes, "link types"))
            {
                if (Key(link.Key, label) is not { } key)
                {
                    continue;
                }

                var directional = link.Directional ?? true;
                var forward = Label(link.Forward, $"The forward label of link type '{key}'");
                var reverse = Label(link.Reverse, $"The reverse label of link type '{key}'");
                linkTypes.Add(new ReferenceTypeDefinition
                {
                    Key = key,
                    Name = Label(link.Name, $"The name of link type '{key}'"),
                    ForwardLabel = forward,
                    // A link that reads the same from both ends needs only one label.
                    ReverseLabel = !directional && reverse.Length == 0 ? forward : reverse,
                    IsDirectional = directional,
                    IsTimed = link.Timed ?? false,
                });

                var pairs = new HashSet<(string?, string?)>();
                for (var i = 0; i < (link.Pairs?.Count ?? 0) && pairsLeft > 0; i++, pairsLeft--)
                {
                    var where = $"pair {i + 1} of link type '{key}'";
                    if (link.Pairs![i] is not { } pair)
                    {
                        Error(Codes.MissingEntry, $"Entry {where} is empty.");
                        continue;
                    }

                    var from = Endpoint(pair.From, $"The 'from' of {where}", allowUniverse: false, required: false);
                    var to = Endpoint(pair.To, $"The 'to' of {where}", allowUniverse: false, required: false);
                    // An endpoint that was given but refused must not widen the pair to "any type".
                    if ((pair.From is not null && from is null) || (pair.To is not null && to is null))
                    {
                        continue;
                    }

                    if (!pairs.Add((from, to)))
                    {
                        Error(StructureValidator.Codes.DuplicateRule, $"Link type '{key}' lists the pair '{from}' to '{to}' twice.");
                        continue;
                    }

                    linkRules.Add(new ReferenceRuleDefinition { ReferenceTypeKey = key, SourceTypeKey = from, TargetTypeKey = to });
                }
            }

            // Cut-off lists would make the validator report references to the entries left out.
            if (_overLimit)
            {
                return null;
            }

            var structure = new UniverseStructure
            {
                Views = views,
                NodeTypes = types,
                ChildRules = rules,
                ReferenceTypes = linkTypes,
                ReferenceRules = linkRules,
                TagPalette = blank.TagPalette,
                Settings = blank.Settings,
            };
            Issues.AddRange(structure.Validate().Issues);
            return structure;
        }

        private IEnumerable<(T Entry, string Label)> Entries<T>(IReadOnlyList<T?>? list, int max, string what)
            where T : class
        {
            if (list is null)
            {
                yield break;
            }

            if (list.Count > max)
            {
                TooMany(max, what, list.Count);
            }

            for (var i = 0; i < Math.Min(list.Count, max); i++)
            {
                var label = $"entry {i + 1} of the {what}";
                if (list[i] is { } entry)
                {
                    yield return (entry, label);
                }
                else
                {
                    Error(Codes.MissingEntry, $"E{label[1..]} is empty.");
                }
            }
        }

        private void TooMany(int max, string what, long count)
        {
            _overLimit = true;
            Error(Codes.TooMany, $"A design can have at most {max} {what}; this one has {count}.");
        }

        // The key of a view, item type or link type the blueprint defines; null if the entry can't be used at all.
        private string? Key(string? key, string label)
        {
            if (string.IsNullOrEmpty(key))
            {
                Error(Codes.BadKey, $"The key of {label} is missing.");
                return null;
            }

            if (ReservedKeys.Contains(key, StringComparer.Ordinal))
            {
                Error(Codes.ReservedKey, $"The key '{key}' of {label} is reserved.");
                return null;
            }

            if (!KeyRegex().IsMatch(key))
            {
                Error(Codes.BadKey, $"The key '{Short(key)}' of {label} must be a lowercase letter followed by up to 49 letters and digits.");
            }

            // A merely malformed key is kept, so what refers to it isn't also reported as unknown. A huge one is not echoed back.
            return key.Length <= MaxNameLength ? key : null;
        }

        // A reference to a key; the validator reports ones that don't exist.
        private string? Reference(string? key, string what)
        {
            if (key is null || key.Length <= MaxNameLength)
            {
                return key;
            }

            Error(Codes.TooLong, $"{what} is too long to be a key.");
            return null;
        }

        // A type named by a contains rule or a link pair. Planning documents and cross-references are placed automatically.
        private string? Endpoint(string? key, string what, bool allowUniverse, bool required)
        {
            if (key is null)
            {
                if (required)
                {
                    Error(Codes.MissingEntry, $"{what} is missing.");
                }

                return null;
            }

            if (ReservedKeys.Contains(key, StringComparer.Ordinal) && !(allowUniverse && key == UniverseStructure.UniverseSystemKey))
            {
                Error(Codes.ReservedKey, $"{what} can't be '{key}'.");
                return null;
            }

            return Reference(key, what);
        }

        // Names, labels and other short texts; missing ones become "", which the validator reports where one is required.
        private string Label(string? value, string what)
        {
            if (value is null)
            {
                return "";
            }

            if (!CheckCharacters(value, "", what))
            {
                return "";
            }

            CheckLength(value, MaxNameLength, what);
            return value.Length <= MaxNameLength ? value : value[..MaxNameLength];
        }

        // Said here, with what to do about it, rather than by the validator; the type goes on without the view.
        private void CheckViews(List<ViewDefinition> views, List<NodeTypeDefinition> types)
        {
            var known = views.Select(v => v.Key).ToHashSet(StringComparer.Ordinal);
            for (var i = 0; i < types.Count; i++)
            {
                if (types[i].ViewKey is { } view && !known.Contains(view))
                {
                    Error(StructureValidator.Codes.UnknownKey, $"Item type '{types[i].Key}' has view '{Short(view)}', which isn't one of this "
                        + $"design's views ({string.Join(", ", views.Select(v => v.Key))}). Leave view out for types that only sit inside others.");
                    types[i] = types[i] with { ViewKey = null };
                }
            }
        }

        // The app lists a top-level item only under its type's view, and shows no documents panel for the universe itself, so anything
        // else under the universe could be made but never seen.
        private void CheckUniverseRules(string root, List<NodeTypeDefinition> types, List<ChildRuleDefinition> rules)
        {
            foreach (var rule in rules.Where(r => r.ParentKey == root))
            {
                if (types.FirstOrDefault(t => t.Key == rule.ChildKey) is not { } child)
                {
                    continue; // an unknown type, which the validator reports
                }

                if (child.ViewKey is null)
                {
                    Error(Codes.BadValue, $"'{child.Key}' is put under the universe but has no view, so the app would never show it. "
                        + "Give it a view, or put it inside another type.");
                }
                else if (rule.ChildDisplay != ChildDisplay.Nested)
                {
                    Error(Codes.BadValue, $"'{child.Key}' has a view, so under the universe it can only be nested: leave out its show.");
                }
            }
        }

        // Control characters (other than those allowed) and half of a surrogate pair can't be stored, or break the line they're on.
        private bool CheckCharacters(string? value, string allowed, string what)
        {
            for (var i = 0; i < (value?.Length ?? 0); i++)
            {
                var c = value![i];
                if (char.IsControl(c) && !allowed.Contains(c, StringComparison.Ordinal))
                {
                    Error(Codes.BadValue, $"{what} contains a {(allowed.Length == 0 ? "line break or other " : "")}control character.");
                    return false;
                }

                if (char.IsSurrogate(c))
                {
                    if (i + 1 >= value.Length || !char.IsSurrogatePair(c, value[i + 1]))
                    {
                        Error(Codes.BadValue, $"{what} contains a broken character (half of a surrogate pair).");
                        return false;
                    }

                    i++;
                }
            }

            return true;
        }

        private void CheckLength(string? value, int max, string what)
        {
            if (value?.Length > max)
            {
                Error(Codes.TooLong, $"{what} is longer than {max} characters.");
            }
        }

        private T Choice<T>(string? value, T fallback, string what)
            where T : struct, Enum
        {
            if (value is null)
            {
                return fallback;
            }

            foreach (var choice in Enum.GetValues<T>())
            {
                if (Text(choice) == value)
                {
                    return choice;
                }
            }

            Error(Codes.BadValue, $"{what} is '{Short(value)}'; it must be one of: {string.Join(", ", Enum.GetValues<T>().Select(Text))}.");
            return fallback;
        }

        private static string Short(string value) => value.Length <= 50 ? value : value[..50] + "...";
    }
}

/// <summary>A tab. <see cref="Kind"/> is <c>tree</c> (default), <c>tabbedLists</c> or <c>list</c>.</summary>
public sealed record ViewBlueprint
{
    public string? Key { get; init; }
    public string? Name { get; init; }
    public string? Kind { get; init; }

    /// <summary>The link type the view offers to filter by (F-23).</summary>
    public string? FilterLinkType { get; init; }
}

/// <summary>A kind of item. <see cref="Dates"/> is <c>none</c>, <c>point</c> or <c>period</c>.</summary>
public sealed record ItemTypeBlueprint
{
    public string? Key { get; init; }
    public string? Name { get; init; }
    public string? Plural { get; init; }
    public string? View { get; init; }
    public bool? HasDocument { get; init; }
    public string? Dates { get; init; }
    public string? ManuscriptRole { get; init; }
    public string? Color { get; init; }

    /// <summary>Name given to new items; "New {name}" if null.</summary>
    public string? NewName { get; init; }

    /// <summary>Whether this type's document may reference other items. Null means yes; only types with a document have one.</summary>
    public bool? CrossReferences { get; init; }
}

/// <summary>
/// Which types go under which. <see cref="Parent"/> may be <c>universe</c>, to set how a top-level type is ordered or labelled.
/// <see cref="Show"/> is <c>nested</c>, <c>documentsPanel</c>, <c>editButton</c> or <c>hidden</c>; <see cref="Order"/> is
/// <c>manual</c>, <c>alphabetical</c> or <c>byDate</c>.
/// </summary>
public sealed record ContainmentBlueprint
{
    public string? Parent { get; init; }
    public string? Child { get; init; }
    public string? Show { get; init; }
    public string? Order { get; init; }
    public bool? CreateAutomatically { get; init; }
    public string? CreateLabel { get; init; }
}

/// <summary>A kind of link. With no <see cref="Pairs"/>, any item can be linked to any other.</summary>
public sealed record LinkTypeBlueprint
{
    public string? Key { get; init; }
    public string? Name { get; init; }
    public string? Forward { get; init; }
    public string? Reverse { get; init; }
    public bool? Directional { get; init; }
    public bool? Timed { get; init; }
    public IReadOnlyList<LinkPairBlueprint?>? Pairs { get; init; }
}

/// <summary>An allowed source and target; a null end means any type.</summary>
public sealed record LinkPairBlueprint
{
    public string? From { get; init; }
    public string? To { get; init; }
}

/// <summary>What <see cref="StructureBlueprint.Build"/> made. <see cref="Structure"/> is null if there are errors.</summary>
public sealed record BlueprintBuildResult(UniverseStructure? Structure, IReadOnlyList<StructureIssue> Issues)
{
    public bool IsValid => Structure is not null;
    public IEnumerable<StructureIssue> Errors => Issues.Where(i => i.Severity == IssueSeverity.Error);
    public IEnumerable<StructureIssue> Warnings => Issues.Where(i => i.Severity == IssueSeverity.Warning);
}
