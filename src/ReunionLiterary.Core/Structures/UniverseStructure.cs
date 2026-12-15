using ReunionLiterary.Core.Tags;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// A universe's whole configuration (A.12, F-110.1): views, node types, child rules, reference
/// types and rules, plus the default tag palette and settings. Never content. Parts refer to each
/// other by template-local keys, never database IDs. Serialized as JSON by <see cref="StructureJson"/>.
/// </summary>
public sealed record UniverseStructure
{
    /// <summary>The definition format written by this version of the app.</summary>
    public const int CurrentDefinitionVersion = 1;

    /// <summary>The <c>systemKey</c> of the root type every structure has.</summary>
    public const string UniverseSystemKey = "universe";

    public int DefinitionVersion { get; init; } = CurrentDefinitionVersion;

    public IReadOnlyList<ViewDefinition> Views { get; init; } = [];

    public IReadOnlyList<NodeTypeDefinition> NodeTypes { get; init; } = [];

    public IReadOnlyList<ChildRuleDefinition> ChildRules { get; init; } = [];

    public IReadOnlyList<ReferenceTypeDefinition> ReferenceTypes { get; init; } = [];

    public IReadOnlyList<ReferenceRuleDefinition> ReferenceRules { get; init; } = [];

    /// <summary>Ten colors (<c>#RRGGBB</c>), one per tag palette slot.</summary>
    public IReadOnlyList<string> TagPalette { get; init; } = [];

    /// <summary>Default universe settings (A.9), as invariant-culture strings.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>Checks the A.12 rules. See <see cref="StructureValidator"/>.</summary>
    public StructureValidationResult Validate() => StructureValidator.Validate(this);
}

/// <summary>A tab of the universe (<c>UniverseViews</c>).</summary>
public sealed record ViewDefinition
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public string? Icon { get; init; }
    public int SortOrder { get; init; }
    public ViewKind Kind { get; init; }

    /// <summary>Optional "filter by referenced target" control (general form of F-23).</summary>
    public string? FilterReferenceTypeKey { get; init; }
}

/// <summary>A kind of node (<c>NodeTypes</c>).</summary>
public sealed record NodeTypeDefinition
{
    public required string Key { get; init; }

    /// <summary>Stable key that code may rely on (e.g. <c>storyText</c>); null for user-made types.</summary>
    public string? SystemKey { get; init; }

    /// <summary>System types can be renamed and recolored but not archived.</summary>
    public bool IsSystem { get; init; }

    public required string Name { get; init; }
    public required string PluralName { get; init; }

    /// <summary>Name given to new nodes. Empty for the universe root, which takes the universe's name.</summary>
    public string DefaultNewName { get; init; } = "";

    public bool HasDocument { get; init; }

    /// <summary>Whether nodes of this type have dates. Turning it off hides the dates nodes already have; they are kept (turning it back on shows them).</summary>
    public NodeDateMode DateMode { get; init; }

    /// <summary>The view where nodes of this type appear at the top level; null for types that only appear under others.</summary>
    public string? ViewKey { get; init; }

    public int SortOrder { get; init; }

    /// <summary><c>#RRGGBB</c> or <c>#AARRGGBB</c>; null for the universe root.</summary>
    public string? ColorHex { get; init; }

    public string? Icon { get; init; }
    public Tag DefaultTag { get; init; } = Tag.Default;
    public ManuscriptRole ManuscriptRole { get; init; }
}

/// <summary>Which types may be children of which (<c>NodeTypeChildRules</c>).</summary>
public sealed record ChildRuleDefinition
{
    public required string ParentKey { get; init; }
    public required string ChildKey { get; init; }
    public int Min { get; init; }

    /// <summary>Null means unlimited.</summary>
    public int? Max { get; init; }

    /// <summary>Create <see cref="Min"/> children automatically when the parent is created.</summary>
    public bool AutoCreate { get; init; }

    public ChildOrdering Ordering { get; init; }
    public ChildDisplay ChildDisplay { get; init; }
    public string? CreateLabel { get; init; }
    public string? ColorHex { get; init; }
    public string? Icon { get; init; }
}

/// <summary>A kind of link between nodes (<c>ReferenceTypes</c>).</summary>
public sealed record ReferenceTypeDefinition
{
    public required string Key { get; init; }
    public string? SystemKey { get; init; }
    public required string Name { get; init; }

    /// <summary>Shown on the source, e.g. "appears in".</summary>
    public required string ForwardLabel { get; init; }

    /// <summary>Shown on the target, e.g. "features".</summary>
    public required string ReverseLabel { get; init; }

    public string? ColorHex { get; init; }
    public string? Icon { get; init; }

    /// <summary>
    /// False for a link that reads the same from both ends ("married to"): it has one label (the reverse label is kept equal to
    /// the forward one), its rules match either way round, and it is stored once. Fixed once links of the type exist.
    /// </summary>
    public bool IsDirectional { get; init; } = true;

    /// <summary>
    /// True for a link that lasts for a period ("married 1955–1980"): each link has an optional start and end (<see cref="PartialDate"/>)
    /// and a pair may be linked more than once. False for a link that is always true ("child of").
    /// </summary>
    public bool IsTimed { get; init; }
}

/// <summary>An allowed source and target for a reference type. A type with no rules allows any pair.</summary>
public sealed record ReferenceRuleDefinition
{
    public required string ReferenceTypeKey { get; init; }

    /// <summary>Null means any type.</summary>
    public string? SourceTypeKey { get; init; }

    /// <summary>Null means any type.</summary>
    public string? TargetTypeKey { get; init; }
}
