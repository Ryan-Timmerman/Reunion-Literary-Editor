using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Data.Entities;

// The universe's structure (A.2 "Configuration"): not versioned (Q-02). Once anything uses a row,
// it is archived, never deleted.

/// <summary><c>UniverseViews</c>: the universe's tabs (F-110.6).</summary>
public class UniverseView
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Unique per universe; also the URL segment.</summary>
    public required string Key { get; set; }

    public required string Name { get; set; }
    public string? Icon { get; set; }
    public int SortOrder { get; set; }
    public ViewKind Kind { get; set; }
    public Guid? FilterReferenceTypeId { get; set; }
    public bool IsArchived { get; set; }
}

/// <summary><c>NodeTypes</c> (A.2, R-07).</summary>
public class NodeType
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Stable key code may rely on (never the name). Unique per universe when not null.</summary>
    public string? SystemKey { get; set; }

    public bool IsSystem { get; set; }
    public required string Name { get; set; }
    public required string PluralName { get; set; }
    public required string DefaultNewName { get; set; }
    public bool HasDocument { get; set; }

    /// <summary>Whether nodes of this type have dates (their revisions' <c>StartText</c>/<c>EndText</c>).</summary>
    public NodeDateMode DateMode { get; set; }

    /// <summary>The view where nodes of this type appear at the top level; null if only nested.</summary>
    public Guid? ViewId { get; set; }

    public int SortOrder { get; set; }

    /// <summary><c>#RRGGBB</c> or <c>#AARRGGBB</c>; empty for the universe root.</summary>
    public required string ColorHex { get; set; }

    public string? Icon { get; set; }
    public int DefaultTagShape { get; set; }
    public int DefaultTagFill { get; set; }
    public int DefaultTagStroke { get; set; }
    public int DefaultTagBackground { get; set; }
    public ManuscriptRole ManuscriptRole { get; set; }
    public bool IsArchived { get; set; }

    /// <summary>
    /// The template-local key this type had in the structure it was created from. Lets a universe's
    /// structure be read back as a <see cref="UniverseStructure"/> (copy a structure, save as template)
    /// with the same keys. Not in the A.2 table; added in Phase 2.
    /// </summary>
    public required string Key { get; set; }
}

/// <summary><c>NodeTypeChildRules</c>: which types may be children of which, and how many.</summary>
public class NodeTypeChildRule
{
    public Guid Id { get; set; }

    /// <summary>Copy of the parent type's universe, so structure reads need no join.</summary>
    public Guid UniverseId { get; set; }

    public Guid ParentNodeTypeId { get; set; }
    public Guid ChildNodeTypeId { get; set; }
    public int MinChildren { get; set; }

    /// <summary>Null means unlimited.</summary>
    public int? MaxChildren { get; set; }

    public bool AutoCreate { get; set; }
    public ChildOrdering ChildrenOrdering { get; set; }
    public ChildDisplay ChildDisplay { get; set; }
    public string? CreateLabel { get; set; }
    public string? ColorHex { get; set; }
    public string? Icon { get; set; }

    /// <summary>
    /// Removed by a structure edit (A.12). An archived rule allows no new placements, but nodes already placed keep its
    /// display, ordering and label. Rules are never deleted; re-adding the pair un-archives the row.
    /// </summary>
    public bool IsArchived { get; set; }
}

/// <summary><c>ReferenceTypes</c> (R-05).</summary>
public class ReferenceType
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }
    public string? SystemKey { get; set; }
    public required string Name { get; set; }
    public required string ForwardLabel { get; set; }
    public required string ReverseLabel { get; set; }
    public string? ColorHex { get; set; }
    public string? Icon { get; set; }
    public bool IsArchived { get; set; }

    /// <summary>False: reads the same from both ends and is stored once, lower node ID as the source (see ReferenceTypeDefinition).</summary>
    public bool IsDirectional { get; set; } = true;

    /// <summary>True: each link has an optional start and end date, and a pair may be linked more than once.</summary>
    public bool IsTimed { get; set; }

    /// <summary>The template-local key (see <see cref="NodeType.Key"/>).</summary>
    public required string Key { get; set; }
}

/// <summary><c>ReferenceTypeRules</c>: allowed endpoints. A reference type with no rules allows any pair.</summary>
public class ReferenceTypeRule
{
    public Guid Id { get; set; }

    /// <summary>Copy of the reference type's universe.</summary>
    public Guid UniverseId { get; set; }

    public Guid ReferenceTypeId { get; set; }

    /// <summary>Null means any type.</summary>
    public Guid? SourceNodeTypeId { get; set; }

    /// <summary>Null means any type.</summary>
    public Guid? TargetNodeTypeId { get; set; }

    /// <summary>Removed by a structure edit (A.12). Allows no new references; existing ones stay.</summary>
    public bool IsArchived { get; set; }
}
