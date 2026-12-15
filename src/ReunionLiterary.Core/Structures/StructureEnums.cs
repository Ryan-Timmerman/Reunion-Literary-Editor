namespace ReunionLiterary.Core.Structures;

// Values are stored as integers in the database (A.2), so never renumber them.

/// <summary>The UI a view (tab) uses (<c>UniverseViews.Kind</c>, F-110.6).</summary>
public enum ViewKind
{
    Tree = 0,
    TabbedLists = 1,
    List = 2,
}

/// <summary>A node type's part in manuscript export (<c>NodeTypes.ManuscriptRole</c>, F-17).</summary>
public enum ManuscriptRole
{
    None = 0,
    /// <summary>The export root, e.g. Book.</summary>
    Manuscript = 1,
    /// <summary>Starts a new page with "Chapter N".</summary>
    Chapter = 2,
    /// <summary>Separated from the previous section by "#".</summary>
    Section = 3,
    /// <summary>Contributes its document.</summary>
    Text = 4,
}

/// <summary>How children are ordered (<c>NodeTypeChildRules.ChildrenOrdering</c>).</summary>
public enum ChildOrdering
{
    /// <summary>By the fractional sort key.</summary>
    Manual = 0,
    /// <summary>By name; sort keys are ignored.</summary>
    Alphabetical = 1,
    /// <summary>By the child's start date (earliest first, undated last, then by name); the child type must have dates.</summary>
    ByDate = 2,
}

/// <summary>Whether nodes of a type carry dates (<c>NodeTypes.DateMode</c>): ISO 8601 text, see <c>PartialDate</c>.</summary>
public enum NodeDateMode
{
    /// <summary>No dates.</summary>
    None = 0,
    /// <summary>A start only: a point in time (a battle, a birth).</summary>
    Point = 1,
    /// <summary>A start and an optional end (a reign, a war).</summary>
    Period = 2,
}

/// <summary>How children of a type appear under their parent (<c>NodeTypeChildRules.ChildDisplay</c>).</summary>
public enum ChildDisplay
{
    /// <summary>Child nodes in a Tree view. Has no effect in other view kinds.</summary>
    Nested = 0,
    /// <summary>Listed in the parent's documents panel.</summary>
    DocumentsPanel = 1,
    /// <summary>A single document opened from the parent's "Edit" button. Needs max 1 and a document-bearing child.</summary>
    EditButton = 2,
    Hidden = 3,
}
