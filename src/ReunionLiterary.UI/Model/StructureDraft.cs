using ReunionLiterary.Core.Structures;
using System.Text;
using ReunionLiterary.Core.Tags;

namespace ReunionLiterary.UI.Model;

/// <summary>A view being edited (<see cref="ViewDefinition"/>).</summary>
public sealed class ViewDraft
{
    public required string Key { get; init; }
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    public ViewKind Kind { get; set; }
    public string? FilterReferenceTypeKey { get; set; }
}

/// <summary>A node type being edited (<see cref="NodeTypeDefinition"/>).</summary>
public sealed class TypeDraft
{
    public required string Key { get; init; }
    public string? SystemKey { get; init; }
    public bool IsSystem { get; init; }
    public string Name { get; set; } = "";
    public string PluralName { get; set; } = "";
    public string DefaultNewName { get; set; } = "";
    public bool HasDocument { get; set; }

    public NodeDateMode DateMode { get; set; }
    public string? ViewKey { get; set; }
    public string? ColorHex { get; set; }
    public string? Icon { get; set; }
    public TagShape Shape { get; set; }
    public int Fill { get; set; }
    public int Stroke { get; set; }
    public int Background { get; set; }
    public ManuscriptRole ManuscriptRole { get; set; }

    /// <summary>The universe root: the one type with no view, color or parent that every structure has.</summary>
    public bool IsRoot => SystemKey == UniverseStructure.UniverseSystemKey;
}

/// <summary>A child rule being edited (<see cref="ChildRuleDefinition"/>).</summary>
public sealed class ChildRuleDraft
{
    public required string ParentKey { get; set; }
    public required string ChildKey { get; set; }
    public int Min { get; set; }
    public int? Max { get; set; }
    public bool AutoCreate { get; set; }
    public ChildOrdering Ordering { get; set; }
    public ChildDisplay ChildDisplay { get; set; }
    public string? CreateLabel { get; set; }
    public string? ColorHex { get; set; }
    public string? Icon { get; set; }
}

/// <summary>A reference type being edited (<see cref="ReferenceTypeDefinition"/>).</summary>
public sealed class ReferenceTypeDraft
{
    public required string Key { get; init; }
    public string? SystemKey { get; init; }
    public string Name { get; set; } = "";
    public string ForwardLabel { get; set; } = "";
    public string ReverseLabel { get; set; } = "";

    /// <summary>False: reads the same from both ends ("married to"); then <see cref="ReverseLabel"/> always equals the forward label.</summary>
    public bool IsDirectional { get; set; } = true;

    /// <summary>True: each link has a period ("married 1955–1980").</summary>
    public bool IsTimed { get; set; }

    public string? ColorHex { get; set; }
    public string? Icon { get; set; }
}

/// <summary>A reference rule being edited (<see cref="ReferenceRuleDefinition"/>); a null type means any type.</summary>
public sealed class ReferenceRuleDraft
{
    public required string ReferenceTypeKey { get; set; }
    public string? SourceTypeKey { get; set; }
    public string? TargetTypeKey { get; set; }
}

/// <summary>
/// A <see cref="UniverseStructure"/> being edited (F-110.3, F-111): mutable, so a form can bind to it, and every rule about how
/// the parts fit together lives here in C# (views and types stay consistent, keys stay unique, a rule never points at a part
/// that was removed) while the component only draws it. <see cref="ToStructure"/> turns it back into the record the services take;
/// <see cref="Validate"/> is the same A.12 check they run, so what the editor accepts is what can be saved.
/// </summary>
public sealed class StructureDraft
{
    private int _definitionVersion = UniverseStructure.CurrentDefinitionVersion;
    private IReadOnlyDictionary<string, string> _settings = new Dictionary<string, string>();

    // The sort-order values the lists had when loaded, so an untouched list is written back with the same numbers.
    private List<int> _viewOrders = [];
    private List<int> _typeOrders = [];
    private bool _viewsMoved;
    private bool _typesMoved;

    /// <summary>Keys a new view, type or reference type must not take (archived parts of a universe being edited).</summary>
    public HashSet<string> ReservedKeys { get; } = new(StringComparer.Ordinal);

    public List<ViewDraft> Views { get; } = [];
    public List<TypeDraft> Types { get; } = [];
    public List<ChildRuleDraft> ChildRules { get; } = [];
    public List<ReferenceTypeDraft> ReferenceTypes { get; } = [];
    public List<ReferenceRuleDraft> ReferenceRules { get; } = [];

    /// <summary>The ten tag colors (<c>#RRGGBB</c>).</summary>
    public List<string> TagPalette { get; } = [];

    public static StructureDraft From(UniverseStructure structure)
    {
        ArgumentNullException.ThrowIfNull(structure);
        var draft = new StructureDraft { _definitionVersion = structure.DefinitionVersion, _settings = structure.Settings };
        var views = structure.Views.OrderBy(v => v.SortOrder).ToList(); // a stable sort: equal numbers keep their order
        draft._viewOrders = [.. views.Select(v => v.SortOrder)];
        draft.Views.AddRange(views.Select(v => new ViewDraft
        {
            Key = v.Key, Name = v.Name, Icon = v.Icon, Kind = v.Kind, FilterReferenceTypeKey = v.FilterReferenceTypeKey,
        }));

        var types = structure.NodeTypes.OrderBy(t => t.SortOrder).ToList();
        draft._typeOrders = [.. types.Select(t => t.SortOrder)];
        draft.Types.AddRange(types.Select(t => new TypeDraft
        {
            Key = t.Key, SystemKey = t.SystemKey, IsSystem = t.IsSystem, Name = t.Name, PluralName = t.PluralName,
            DefaultNewName = t.DefaultNewName, HasDocument = t.HasDocument, DateMode = t.DateMode, ViewKey = t.ViewKey, ColorHex = t.ColorHex, Icon = t.Icon,
            Shape = t.DefaultTag.Shape, Fill = t.DefaultTag.Fill, Stroke = t.DefaultTag.Stroke, Background = t.DefaultTag.Background,
            ManuscriptRole = t.ManuscriptRole,
        }));

        draft.ChildRules.AddRange(structure.ChildRules.Select(r => new ChildRuleDraft
        {
            ParentKey = r.ParentKey, ChildKey = r.ChildKey, Min = r.Min, Max = r.Max, AutoCreate = r.AutoCreate, Ordering = r.Ordering,
            ChildDisplay = r.ChildDisplay, CreateLabel = r.CreateLabel, ColorHex = r.ColorHex, Icon = r.Icon,
        }));
        draft.ReferenceTypes.AddRange(structure.ReferenceTypes.Select(r => new ReferenceTypeDraft
        {
            Key = r.Key, SystemKey = r.SystemKey, Name = r.Name, ForwardLabel = r.ForwardLabel, ReverseLabel = r.ReverseLabel,
            IsDirectional = r.IsDirectional, IsTimed = r.IsTimed, ColorHex = r.ColorHex, Icon = r.Icon,
        }));
        draft.ReferenceRules.AddRange(structure.ReferenceRules.Select(r => new ReferenceRuleDraft
        {
            ReferenceTypeKey = r.ReferenceTypeKey, SourceTypeKey = r.SourceTypeKey, TargetTypeKey = r.TargetTypeKey,
        }));
        draft.TagPalette.AddRange(structure.TagPalette);
        return draft;
    }

    public UniverseStructure ToStructure()
    {
        var viewOrders = Renumber(Views.Count, _viewOrders, _viewsMoved);
        var typeOrders = Renumber(Types.Count, _typeOrders, _typesMoved);
        return new UniverseStructure
        {
            DefinitionVersion = _definitionVersion,
            Views = [.. Views.Select((v, i) => new ViewDefinition
            {
                Key = v.Key, Name = v.Name.Trim(), Icon = Blank(v.Icon), SortOrder = viewOrders[i], Kind = v.Kind,
                FilterReferenceTypeKey = v.FilterReferenceTypeKey,
            })],
            NodeTypes = [.. Types.Select((t, i) => new NodeTypeDefinition
            {
                Key = t.Key, SystemKey = t.SystemKey, IsSystem = t.IsSystem, Name = t.Name.Trim(), PluralName = t.PluralName.Trim(),
                DefaultNewName = t.DefaultNewName.Trim(), HasDocument = t.HasDocument, DateMode = t.DateMode, ViewKey = t.ViewKey, SortOrder = typeOrders[i],
                ColorHex = t.IsRoot ? null : Blank(t.ColorHex), Icon = Blank(t.Icon),
                DefaultTag = new Tag(t.Shape, t.Fill, t.Stroke, t.Background), ManuscriptRole = t.ManuscriptRole,
            })],
            ChildRules = [.. ChildRules.Select(r => new ChildRuleDefinition
            {
                ParentKey = r.ParentKey, ChildKey = r.ChildKey, Min = r.Min, Max = r.Max, AutoCreate = r.AutoCreate, Ordering = r.Ordering,
                ChildDisplay = r.ChildDisplay, CreateLabel = Blank(r.CreateLabel), ColorHex = Blank(r.ColorHex), Icon = Blank(r.Icon),
            })],
            ReferenceTypes = [.. ReferenceTypes.Select(r => new ReferenceTypeDefinition
            {
                Key = r.Key, SystemKey = r.SystemKey, Name = r.Name.Trim(), ForwardLabel = r.ForwardLabel.Trim(),
                ReverseLabel = r.IsDirectional ? r.ReverseLabel.Trim() : r.ForwardLabel.Trim(),
                IsDirectional = r.IsDirectional, IsTimed = r.IsTimed, ColorHex = Blank(r.ColorHex), Icon = Blank(r.Icon),
            })],
            ReferenceRules = [.. ReferenceRules.Select(r => new ReferenceRuleDefinition
            {
                ReferenceTypeKey = r.ReferenceTypeKey, SourceTypeKey = r.SourceTypeKey, TargetTypeKey = r.TargetTypeKey,
            })],
            TagPalette = [.. TagPalette],
            Settings = _settings,
        };
    }

    /// <summary>The A.12 check, run on what the draft would save.</summary>
    public StructureValidationResult Validate() => ToStructure().Validate();

    public TypeDraft? Type(string? key) => key is null ? null : Types.FirstOrDefault(t => t.Key == key);

    public TypeDraft Root => Types.First(t => t.IsRoot);

    public ReferenceTypeDraft? ReferenceType(string? key) => key is null ? null : ReferenceTypes.FirstOrDefault(t => t.Key == key);

    // ---- Views ----

    public ViewDraft AddView(string name, ViewKind kind = ViewKind.Tree)
    {
        var view = new ViewDraft { Key = MakeKey(name, Views.Select(v => v.Key).Concat(ReservedKeys)), Name = name.Trim(), Kind = kind };
        Views.Add(view);
        return view;
    }

    /// <summary>Removes a view; its types lose their view, and the rule under the root that placed them in it. Any that no other rule reaches are flagged by <see cref="Validate"/>.</summary>
    public void RemoveView(ViewDraft view)
    {
        Views.Remove(view);
        foreach (var type in Types.Where(t => t.ViewKey == view.Key).ToList())
        {
            SetView(type, null);
        }
    }

    public void MoveView(ViewDraft view, int delta) => _viewsMoved |= Move(Views, view, delta);

    // ---- Node types ----

    /// <summary>
    /// Adds a type. With a view it appears at the top level there, so the root gets the rule that allows it
    /// (<see cref="StructureValidator.Codes.TopLevelNotUnderRoot"/>).
    /// </summary>
    public TypeDraft AddType(string name, string? viewKey = null, bool hasDocument = false, NodeDateMode dateMode = NodeDateMode.None)
    {
        var trimmed = name.Trim();
        var type = new TypeDraft
        {
            Key = MakeKey(trimmed, Types.Select(t => t.Key).Concat(ReservedKeys)),
            Name = trimmed,
            PluralName = Plural(trimmed),
            DefaultNewName = $"New {trimmed}",
            HasDocument = hasDocument,
            DateMode = dateMode,
            ColorHex = "#808080",
        };
        Types.Add(type);
        SetView(type, viewKey);
        return type;
    }

    /// <summary>
    /// Puts a type in a view (or none). A type in a view needs the root's rule for it, which is added here; taking it out of
    /// its view removes that rule again if it is the plain nested one (a documents-panel rule on the root is something else).
    /// </summary>
    public void SetView(TypeDraft type, string? viewKey)
    {
        var hadView = type.ViewKey is not null;
        type.ViewKey = viewKey;
        if (type.IsRoot)
        {
            return;
        }

        if (viewKey is not null && !ChildRules.Any(r => r.ParentKey == Root.Key && r.ChildKey == type.Key))
        {
            AddChildRule(Root.Key, type.Key, ChildDisplay.Nested);
        }
        else if (viewKey is null && hadView)
        {
            ChildRules.RemoveAll(r => r.ParentKey == Root.Key && r.ChildKey == type.Key && r.ChildDisplay == ChildDisplay.Nested);
        }
    }

    /// <summary>Whether a type can be removed: system types can't (A.12), and the root least of all.</summary>
    public static bool CanRemove(TypeDraft type) => !type.IsSystem;

    /// <summary>Removes a type and every rule that mentions it, and clears what pointed at it.</summary>
    public bool RemoveType(TypeDraft type)
    {
        if (!CanRemove(type))
        {
            return false;
        }

        Types.Remove(type);
        ChildRules.RemoveAll(r => r.ParentKey == type.Key || r.ChildKey == type.Key);
        ReferenceRules.RemoveAll(r => r.SourceTypeKey == type.Key || r.TargetTypeKey == type.Key);
        return true;
    }

    public void MoveType(TypeDraft type, int delta) => _typesMoved |= Move(Types, type, delta);

    // ---- Child rules ----

    /// <summary>Allows a child type under a parent type. Null if the pair already has a rule, or the child is the root.</summary>
    public ChildRuleDraft? AddChildRule(string parentKey, string childKey, ChildDisplay display = ChildDisplay.Nested)
    {
        if (ChildRules.Any(r => r.ParentKey == parentKey && r.ChildKey == childKey) || Type(childKey) is not { IsRoot: false })
        {
            return null;
        }

        var rule = new ChildRuleDraft { ParentKey = parentKey, ChildKey = childKey, ChildDisplay = display };
        if (display == ChildDisplay.EditButton)
        {
            rule.Max = 1;
        }

        ChildRules.Add(rule);
        return rule;
    }

    /// <summary>
    /// Changes how a rule's children appear. The Edit button means exactly one document child, so choosing it sets the maximum
    /// to 1 (A.12 rule 4); leaving it clears that maximum, which was only there for it.
    /// </summary>
    public static void SetDisplay(ChildRuleDraft rule, ChildDisplay display)
    {
        if (display == ChildDisplay.EditButton)
        {
            rule.Max = 1;
        }
        else if (rule.ChildDisplay == ChildDisplay.EditButton && rule.Max == 1)
        {
            rule.Max = null;
        }

        rule.ChildDisplay = display;
    }

    public void RemoveChildRule(ChildRuleDraft rule) => ChildRules.Remove(rule);

    // ---- Reference types and rules ----

    /// <summary>Adds a reference type. One that reads the same from both ends ignores <paramref name="reverseLabel"/>.</summary>
    public ReferenceTypeDraft AddReferenceType(string name, string forwardLabel, string reverseLabel, bool isDirectional = true, bool isTimed = false)
    {
        var type = new ReferenceTypeDraft
        {
            Key = MakeKey(name, ReferenceTypes.Select(t => t.Key).Concat(ReservedKeys)),
            Name = name.Trim(),
            ForwardLabel = forwardLabel.Trim(),
            ReverseLabel = isDirectional ? reverseLabel.Trim() : forwardLabel.Trim(),
            IsDirectional = isDirectional,
            IsTimed = isTimed,
        };
        ReferenceTypes.Add(type);
        return type;
    }

    /// <summary>Sets the label on the "from" side; a type that reads the same from both ends gets it on the other side too.</summary>
    public static void SetForwardLabel(ReferenceTypeDraft type, string label)
    {
        type.ForwardLabel = label;
        if (!type.IsDirectional)
        {
            type.ReverseLabel = label;
        }
    }

    /// <summary>
    /// Makes a reference type read the same from both ends, or not. Both ends then share one label, and the rules, which would
    /// otherwise name the same pair twice in either order, are cut to one each.
    /// </summary>
    public void SetDirectional(ReferenceTypeDraft type, bool isDirectional)
    {
        type.IsDirectional = isDirectional;
        if (isDirectional)
        {
            return;
        }

        type.ReverseLabel = type.ForwardLabel;
        var seen = new HashSet<(string?, string?)>();
        foreach (var rule in ReferenceRules.Where(r => r.ReferenceTypeKey == type.Key).ToList())
        {
            var pair = string.CompareOrdinal(rule.SourceTypeKey, rule.TargetTypeKey) <= 0 ? (rule.SourceTypeKey, rule.TargetTypeKey) : (rule.TargetTypeKey, rule.SourceTypeKey);
            if (!seen.Add(pair))
            {
                ReferenceRules.Remove(rule);
            }
        }
    }

    /// <summary>Removes a reference type, its rules, and any view filter that used it.</summary>
    public void RemoveReferenceType(ReferenceTypeDraft type)
    {
        ReferenceTypes.Remove(type);
        ReferenceRules.RemoveAll(r => r.ReferenceTypeKey == type.Key);
        foreach (var view in Views.Where(v => v.FilterReferenceTypeKey == type.Key))
        {
            view.FilterReferenceTypeKey = null;
        }
    }

    /// <summary>Allows a reference from a source type to a target type (null = any). Null if that rule exists.</summary>
    public ReferenceRuleDraft? AddReferenceRule(string referenceTypeKey, string? sourceTypeKey, string? targetTypeKey)
    {
        var bothWays = ReferenceType(referenceTypeKey) is { IsDirectional: false };
        if (ReferenceRules.Any(r => r.ReferenceTypeKey == referenceTypeKey
            && ((r.SourceTypeKey == sourceTypeKey && r.TargetTypeKey == targetTypeKey)
                || (bothWays && r.SourceTypeKey == targetTypeKey && r.TargetTypeKey == sourceTypeKey))))
        {
            return null;
        }

        var rule = new ReferenceRuleDraft { ReferenceTypeKey = referenceTypeKey, SourceTypeKey = sourceTypeKey, TargetTypeKey = targetTypeKey };
        ReferenceRules.Add(rule);
        return rule;
    }

    public void RemoveReferenceRule(ReferenceRuleDraft rule) => ReferenceRules.Remove(rule);

    // ---- Helpers ----

    /// <summary>
    /// A key made from a name ("Family Line" gives <c>familyLine</c>) that isn't in <paramref name="taken"/>: a number is
    /// added if it is. Keys never change once made, so renaming a part keeps everything that refers to it.
    /// </summary>
    public static string MakeKey(string name, IEnumerable<string> taken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var used = taken.ToHashSet(StringComparer.Ordinal);
        var builder = new StringBuilder();
        var upperNext = false;
        foreach (var c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c))
            {
                upperNext = builder.Length > 0;
                continue;
            }

            builder.Append(builder.Length == 0 ? char.ToLowerInvariant(c) : upperNext ? char.ToUpperInvariant(c) : c);
            upperNext = false;
        }

        var key = builder.Length == 0 ? "item" : builder.ToString();
        if (char.IsAsciiDigit(key[0]))
        {
            key = "n" + key;
        }

        var candidate = key;
        for (var n = 2; used.Contains(candidate); n++)
        {
            candidate = key + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    /// <summary>A simple English plural for a new type's plural name ("Person" and "Family" are for the user to correct).</summary>
    public static string Plural(string name)
    {
        if (name.Length == 0)
        {
            return name;
        }

        return name switch
        {
            _ when name.EndsWith('y') && name.Length > 1 && !"aeiou".Contains(char.ToLowerInvariant(name[^2]), StringComparison.Ordinal) => name[..^1] + "ies",
            _ when name.EndsWith('s') || name.EndsWith('x') || name.EndsWith("ch", StringComparison.Ordinal) || name.EndsWith("sh", StringComparison.Ordinal) => name + "es",
            _ => name + "s",
        };
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static bool Move<T>(List<T> list, T item, int delta)
    {
        var index = list.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= list.Count)
        {
            return false;
        }

        (list[index], list[target]) = (list[target], list[index]);
        return true;
    }

    /// <summary>
    /// The sort orders to write for a list of <paramref name="count"/> items: the numbers it was loaded with (so an untouched list
    /// is unchanged), or 0 to n-1 once something was moved. Items added since get the numbers after the last.
    /// </summary>
    private static List<int> Renumber(int count, List<int> loaded, bool moved)
    {
        var orders = new List<int>(loaded.Take(count));
        while (orders.Count < count)
        {
            orders.Add(orders.Count == 0 ? 0 : orders[^1] + 1);
        }

        // Equal numbers are fine as loaded (types in different views share them), but a move needs a strict order to mean anything.
        return moved ? [.. Enumerable.Range(0, count)] : orders;
    }
}
