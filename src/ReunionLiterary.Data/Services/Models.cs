using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;

namespace ReunionLiterary.Data.Services;

// What the services return. Content values in them are already unprotected (A.13 rule 1).

/// <summary>A universe as listed: its name and description come from the root node (A.2).</summary>
public sealed record UniverseSummary(
    Guid Id, Guid RootNodeId, string Name, string Description, Guid OwnerUserId, DateTime CreatedAt, DateTime? ArchivedAt = null,
    UniverseRole Role = UniverseRole.None, string OwnerName = "")
{
    public bool IsArchived => ArchivedAt is not null;
}

/// <summary>
/// What the dashboard shows about a universe (F-06): its manuscript words (null when its structure has no
/// manuscript text), the words in all its documents, its latest change if any, and its live nodes per type.
/// </summary>
public sealed record UniverseActivity(int? ManuscriptWords, int TotalWords, DateTime? LastEditedAt, IReadOnlyList<NodeTypeTally> Types);

/// <summary>How many live nodes of one type a universe has and the words in their documents, with the type's configured names and color.</summary>
public sealed record NodeTypeTally(Guid NodeTypeId, string Name, string PluralName, string ColorHex, int Nodes, int Words, bool HasDocument);

/// <summary>
/// A universe's structure rows with their IDs (A.2 "Configuration"), including archived ones: what the
/// UI builds its views and create menus from, and the IDs that node and reference writes take.
/// </summary>
public sealed record UniverseStructureRows(
    IReadOnlyList<ViewInfo> Views,
    IReadOnlyList<NodeTypeInfo> NodeTypes,
    IReadOnlyList<ChildRuleInfo> ChildRules,
    IReadOnlyList<ReferenceTypeInfo> ReferenceTypes,
    IReadOnlyList<ReferenceRuleInfo> ReferenceRules)
{
    /// <summary>The node type with <paramref name="systemKey"/>, or null if this universe has none (A.2 <c>SystemKey</c>).</summary>
    public NodeTypeInfo? NodeTypeBySystemKey(string systemKey) => NodeTypes.FirstOrDefault(t => t.SystemKey == systemKey);

    /// <summary>The reference type with <paramref name="systemKey"/>, or null if this universe has none.</summary>
    public ReferenceTypeInfo? ReferenceTypeBySystemKey(string systemKey) => ReferenceTypes.FirstOrDefault(t => t.SystemKey == systemKey);
}

public sealed record ViewInfo(
    Guid Id, string Key, string Name, string? Icon, int SortOrder, ViewKind Kind, Guid? FilterReferenceTypeId, bool IsArchived);

public sealed record NodeTypeInfo(
    Guid Id,
    string Key,
    string? SystemKey,
    bool IsSystem,
    string Name,
    string PluralName,
    string DefaultNewName,
    bool HasDocument,
    Guid? ViewId,
    int SortOrder,
    string ColorHex,
    string? Icon,
    Tag DefaultTag,
    ManuscriptRole ManuscriptRole,
    bool IsArchived,
    NodeDateMode DateMode = NodeDateMode.None);

public sealed record ChildRuleInfo(
    Guid Id,
    Guid ParentNodeTypeId,
    Guid ChildNodeTypeId,
    int MinChildren,
    int? MaxChildren,
    bool AutoCreate,
    ChildOrdering Ordering,
    ChildDisplay ChildDisplay,
    string? CreateLabel,
    string? ColorHex,
    string? Icon,
    bool IsArchived = false);

public sealed record ReferenceTypeInfo(
    Guid Id, string Key, string? SystemKey, string Name, string ForwardLabel, string ReverseLabel, string? ColorHex, string? Icon, bool IsArchived,
    bool IsDirectional = true, bool IsTimed = false);

/// <summary>An allowed source/target pair; a null type means any type.</summary>
public sealed record ReferenceRuleInfo(Guid Id, Guid ReferenceTypeId, Guid? SourceNodeTypeId, Guid? TargetNodeTypeId, bool IsArchived = false);

/// <summary>One node's metadata revision: the current one, or the one visible at a snapshot time.</summary>
public sealed record NodeSnapshot(
    Guid NodeId,
    Guid UniverseId,
    Guid NodeTypeId,
    Guid? ParentNodeId,
    string Name,
    string Description,
    Tag Tag,
    string Sort,
    bool IsDeleted,
    Guid RevisionId,
    DateTime ValidFrom,
    DateTime? ValidTo,
    Guid EditedBy,
    string Start = "",
    string End = "",
    Guid? AgentTokenId = null);

/// <summary>A node in a subtree, with its depth below the subtree's root (0 = the root).</summary>
public sealed record TreeNode(NodeSnapshot Node, int Depth);

/// <summary>New metadata for a node (A.4 "Edit metadata").</summary>
public sealed record NodeEdit(string Name, string Description, Tag Tag, string? Start = null, string? End = null);

/// <summary>What a new node may start with besides its name (A.4 "Create node"). Dates are <c>PartialDate</c> text, empty for none.</summary>
public sealed record NodeDetails(string Description = "", string Start = "", string End = "");

/// <summary>One document revision.</summary>
public sealed record DocumentSnapshot(
    Guid NodeId,
    Guid RevisionId,
    string ContentHtml,
    string PlainText,
    int WordCount,
    DateTime ValidFrom,
    DateTime? ValidTo,
    Guid EditedBy,
    Guid? AgentTokenId = null);

/// <summary>One saved revision of a document without its content: what the history list shows (F-47.1), cheap to load for every revision.</summary>
/// <remarks><paramref name="AgentTokenId"/> is the agent that saved it for <paramref name="EditedBy"/> (W-14.6); null for a person.</remarks>
public sealed record DocumentRevisionInfo(Guid NodeId, Guid RevisionId, int WordCount, DateTime ValidFrom, DateTime? ValidTo, Guid EditedBy, Guid? AgentTokenId = null);

/// <summary>A user's draft of a document (F-44).</summary>
public sealed record AutoSaveSnapshot(Guid NodeId, Guid BaseDocumentRevisionId, string ContentHtml, int WordCount, DateTime SavedAt);

/// <summary>A label on a document revision (F-47.2).</summary>
public sealed record VersionLabel(
    Guid Id, Guid DocumentRevisionId, string Text, DateTime ValidFrom, DateTime? ValidTo, Guid EditedBy, Guid? AgentTokenId = null);

/// <summary>One lifetime of a link between two nodes.</summary>
public sealed record ReferenceSnapshot(
    Guid Id,
    Guid SourceNodeId,
    Guid TargetNodeId,
    Guid ReferenceTypeId,
    DateTime ValidFrom,
    DateTime? ValidTo,
    Guid CreatedBy,
    Guid? EndedBy,
    string Start = "",
    string End = "",
    Guid? AgentTokenId = null);

/// <summary>A tag palette slot (F-70, F-72).</summary>
public sealed record PaletteSlot(int Slot, string ColorHex, string? Label);

/// <summary>A delete-log entry (F-91): one tombstone revision.</summary>
public sealed record DeleteLogEntry(Guid NodeId, Guid NodeTypeId, string Name, DateTime DeletedAt, Guid DeletedBy);

/// <summary>One thing deleted inside a <see cref="DeleteAction"/>: a descendant of the top node, as it was named when it was deleted.</summary>
public sealed record DeletedItem(Guid NodeId, Guid NodeTypeId, string Name, Guid? ParentNodeId);

/// <summary>
/// One delete action as the delete log shows it (F-91): the node that was deleted and everything that went with it at the same
/// moment. <see cref="RestoredAt"/> is set once an undelete (W-10) has brought the action back; deleting the node again makes a new action.
/// </summary>
/// <param name="NodeId">The top node of the action.</param>
/// <param name="NodeTypeId">Its node type.</param>
/// <param name="Name">Its name when it was deleted.</param>
/// <param name="ParentNodeId">The node it was under (where it returns to), or null for a root.</param>
/// <param name="DeletedAt">When, UTC.</param>
/// <param name="DeletedBy">Who.</param>
/// <param name="RestoredAt">When it was restored, or null while it is still deleted.</param>
/// <param name="RestoredBy">Who restored it (null while deleted).</param>
/// <param name="Items">The descendants that were deleted with it, in no particular order.</param>
/// <param name="DeletedByAgent">The agent token that deleted it for <paramref name="DeletedBy"/> (W-14.6), or null for a person.</param>
/// <param name="RestoredByAgent">The agent token that restored it for <paramref name="RestoredBy"/>, or null.</param>
public sealed record DeleteAction(
    Guid NodeId,
    Guid NodeTypeId,
    string Name,
    Guid? ParentNodeId,
    DateTime DeletedAt,
    Guid DeletedBy,
    DateTime? RestoredAt,
    Guid? RestoredBy,
    IReadOnlyList<DeletedItem> Items,
    Guid? DeletedByAgent = null,
    Guid? RestoredByAgent = null)
{
    /// <summary>Whether an undelete has brought this action back.</summary>
    public bool IsRestored => RestoredAt is not null;
}

/// <summary>A template offered when creating a universe.</summary>
public sealed record TemplateSummary(Guid Id, string? Key, string Name, string Description, bool IsBuiltIn);

/// <summary>
/// A template as an administrator manages it (F-111.3). <c>UpdatedAt</c> is the version an edit must name, so an edit made
/// from an out-of-date copy is refused (A.12).
/// </summary>
public sealed record TemplateDetail(
    Guid Id, string? Key, string Name, string Description, bool IsBuiltIn, bool IsArchived, DateTime UpdatedAt, Guid? SourceUniverseId,
    UniverseStructure Structure);

/// <summary>Where a created or moved node goes among its new siblings (A.6).</summary>
public readonly record struct NodePosition
{
    private NodePosition(PositionKind kind, Guid siblingId)
    {
        Kind = kind;
        SiblingId = siblingId;
    }

    public PositionKind Kind { get; }

    /// <summary>The sibling for <see cref="PositionKind.Before"/> and <see cref="PositionKind.After"/>.</summary>
    public Guid SiblingId { get; }

    public static NodePosition First { get; } = new(PositionKind.First, Guid.Empty);
    public static NodePosition Last { get; } = new(PositionKind.Last, Guid.Empty);

    public static NodePosition Before(Guid siblingId) => new(PositionKind.Before, siblingId);

    public static NodePosition After(Guid siblingId) => new(PositionKind.After, siblingId);
}

public enum PositionKind
{
    Last,
    First,
    Before,
    After,
}

/// <summary>
/// One document in the historical library (F-92): every document that ever existed, whether or not its node is deleted now.
/// Name, parent and <see cref="IsDeleted"/> are the node's latest metadata revision (a tombstone keeps the name it had).
/// </summary>
/// <param name="NodeId">The document's node.</param>
/// <param name="NodeTypeId">Its node type.</param>
/// <param name="Name">Its latest name.</param>
/// <param name="IsDeleted">Whether the node is deleted now.</param>
/// <param name="Owner">The node it belongs to (its parent), or null for a document at the top level, which owns itself.</param>
/// <param name="Revisions">How many revisions of its text were saved.</param>
/// <param name="WordCount">Words in the latest revision.</param>
/// <param name="FirstSaved">When its text was first saved, UTC.</param>
/// <param name="LastSaved">When its text was last saved, UTC.</param>
public sealed record LibraryDocument(
    Guid NodeId,
    Guid NodeTypeId,
    string Name,
    bool IsDeleted,
    LibraryOwner? Owner,
    int Revisions,
    int WordCount,
    DateTime FirstSaved,
    DateTime LastSaved);

/// <summary>The node a library document belongs to (F-92.1 "owning object"), as of its latest revision.</summary>
public sealed record LibraryOwner(Guid NodeId, Guid NodeTypeId, string Name, bool IsDeleted);

/// <summary>
/// One of the current user's pending drafts as the draft manager lists it (F-90.1), without the draft's text (read when opened,
/// <c>GetAutoSaveAsync</c>). The document's name, owner and deleted state are its node's latest; the current revision is the
/// document as saved now, so <see cref="IsOutdated"/> says someone saved after the draft began (W-04.2).
/// </summary>
/// <param name="NodeId">The document's node.</param>
/// <param name="NodeTypeId">Its node type.</param>
/// <param name="Name">Its latest name.</param>
/// <param name="IsDeleted">Whether the node is deleted now (then a draft can only be discarded).</param>
/// <param name="Owner">The node it belongs to, or null (see <see cref="LibraryDocument"/>).</param>
/// <param name="BaseRevisionId">The saved revision the draft started from.</param>
/// <param name="CurrentRevisionId">The document's current saved revision.</param>
/// <param name="CurrentWordCount">Words in the current revision.</param>
/// <param name="CurrentSavedAt">When the current revision was saved, UTC.</param>
/// <param name="CurrentSavedBy">Who saved it.</param>
/// <param name="WordCount">Words in the draft.</param>
/// <param name="SavedAt">When the draft was last written, UTC.</param>
public sealed record AutoSaveInfo(
    Guid NodeId,
    Guid NodeTypeId,
    string Name,
    bool IsDeleted,
    LibraryOwner? Owner,
    Guid BaseRevisionId,
    Guid CurrentRevisionId,
    int CurrentWordCount,
    DateTime CurrentSavedAt,
    Guid CurrentSavedBy,
    int WordCount,
    DateTime SavedAt)
{
    /// <summary>Whether the document was saved after this draft began from an earlier revision.</summary>
    public bool IsOutdated => BaseRevisionId != CurrentRevisionId;
}
