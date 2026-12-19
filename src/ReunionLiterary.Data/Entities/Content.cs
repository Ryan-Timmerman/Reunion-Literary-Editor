namespace ReunionLiterary.Data.Entities;

// Versioned content (A.2). Content columns (A.13 rule 1) are marked; they are only ever written
// and read through IContentProtector by the services.

/// <summary><c>Nodes</c>: the immutable identity of every object, one table for all types (R-01).</summary>
public class Node
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Only <c>NodeService.ChangeTypeAsync</c> changes it (A.4 "Change type"); the node's other history is unaffected.</summary>
    public Guid NodeTypeId { get; set; }

    /// <summary>Equals the first revision's <c>ValidFrom</c>.</summary>
    public DateTime CreatedAt { get; set; }

    public Guid CreatedBy { get; set; }
}

/// <summary><c>NodeRevisions</c>: metadata history. The parent is a node ID, never a revision (R-02).</summary>
public class NodeRevision : IVersioned
{
    public Guid Id { get; set; }
    public Guid NodeId { get; set; }

    /// <summary>Copy of <c>Nodes.UniverseId</c> (A.11).</summary>
    public Guid UniverseId { get; set; }

    /// <summary>Null only for the universe root.</summary>
    public Guid? ParentNodeId { get; set; }

    /// <summary>Content column.</summary>
    public required string Name { get; set; }

    /// <summary>Content column.</summary>
    public required string Description { get; set; }

    public int TagShape { get; set; }
    public int TagFill { get; set; }
    public int TagStroke { get; set; }
    public int TagBackground { get; set; }

    /// <summary>
    /// ISO 8601 start (<c>PartialDate</c>), or empty. Content column, protected like the dates on links (empty stays empty).
    /// Kept even when the node's type no longer has dates (<c>NodeTypes.DateMode</c>): they are hidden, not lost.
    /// </summary>
    public string StartText { get; set; } = "";

    /// <summary>ISO 8601 end, or empty; only types with a period use it. Content column.</summary>
    public string EndText { get; set; } = "";

    /// <summary>Fractional key among siblings (A.6), compared ordinally.</summary>
    public required string Sort { get; set; }

    /// <summary>Tombstone revision (A.4 "Delete node").</summary>
    public bool IsDeleted { get; set; }

    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }

    /// <summary>The agent token that made this revision (W-14.6), or null for a person. Stamped when the row is saved.</summary>
    public Guid? AgentTokenId { get; set; }

    /// <summary>
    /// Set on a revision an unwind wrote (W-14.7): a person putting back what was there before an agent changed it. A purge doesn't count it
    /// as a person's change, because it doesn't build on the agent's text.
    /// </summary>
    public bool IsAgentUndo { get; set; }

    /// <summary>A copy for the next revision in the chain (A.4 "Insert revision").</summary>
    public NodeRevision CopyAsNext(Guid id, DateTime validFrom, Guid editedBy) => new()
    {
        Id = id,
        NodeId = NodeId,
        UniverseId = UniverseId,
        ParentNodeId = ParentNodeId,
        Name = Name,
        Description = Description,
        TagShape = TagShape,
        TagFill = TagFill,
        TagStroke = TagStroke,
        TagBackground = TagBackground,
        StartText = StartText,
        EndText = EndText,
        Sort = Sort,
        IsDeleted = IsDeleted,
        ValidFrom = validFrom,
        ValidTo = null,
        EditedBy = editedBy,
    };
}

/// <summary><c>DocumentRevisions</c>: content history, independent of metadata revisions (R-09).</summary>
public class DocumentRevision : IVersioned
{
    public Guid Id { get; set; }
    public Guid NodeId { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Content column: sanitized HTML.</summary>
    public required string ContentHtml { get; set; }

    /// <summary>Content column: text extracted at save time.</summary>
    public required string PlainText { get; set; }

    /// <summary>Computed at save time with <c>WordCounter</c> (R-13).</summary>
    public int WordCount { get; set; }

    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }

    /// <summary>The agent token that made this revision (W-14.6), or null for a person. Stamped when the row is saved.</summary>
    public Guid? AgentTokenId { get; set; }

    /// <summary>
    /// Set on a revision an unwind wrote (W-14.7): a person putting back what was there before an agent changed it. A purge doesn't count it
    /// as a person's change, because it doesn't build on the agent's text.
    /// </summary>
    public bool IsAgentUndo { get; set; }
}

/// <summary><c>DocumentVersionTags</c>: a user's label on one revision (F-47.2).</summary>
public class DocumentVersionTag : IAgentLifetime
{
    public Guid Id { get; set; }
    public Guid DocumentRevisionId { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Content column.</summary>
    public required string Text { get; set; }

    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }

    /// <summary>The agent that wrote this row (W-14.6); null for a person.</summary>
    public Guid? AgentTokenId { get; set; }

    /// <summary>Written by undoing agents' changes (W-14.7): a person's row, but not a change of their own.</summary>
    public bool IsAgentUndo { get; set; }

    /// <summary>The agent that closed this row (W-14.6); null for a person or while it is open.</summary>
    public Guid? EndedByAgentTokenId { get; set; }

    /// <summary>Closed by undoing agents' changes (W-14.7).</summary>
    public bool IsEndedByAgentUndo { get; set; }
}

/// <summary><c>NodeReferences</c>: typed links; each row is one lifetime of a link.</summary>
public class NodeReference : IAgentLifetime
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }
    public Guid SourceNodeId { get; set; }
    public Guid TargetNodeId { get; set; }
    public Guid ReferenceTypeId { get; set; }

    /// <summary>
    /// When a timed link begins in the family's own history (PartialDate text; "" = not known). Content: written and read only
    /// through IContentProtector, and "" is stored as is. Not to be confused with <see cref="ValidFrom"/>, when the row was written.
    /// </summary>
    public string StartText { get; set; } = "";

    /// <summary>When a timed link ends ("" = not known or still going). Content, like <see cref="StartText"/>.</summary>
    public string EndText { get; set; } = "";

    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid CreatedBy { get; set; }
    public Guid? EndedBy { get; set; }

    /// <summary>The agent that wrote this row (W-14.6); null for a person.</summary>
    public Guid? AgentTokenId { get; set; }

    /// <summary>Written by undoing agents' changes (W-14.7): a person's row, but not a change of their own.</summary>
    public bool IsAgentUndo { get; set; }

    /// <summary>The agent that closed this row (W-14.6); null for a person or while it is open.</summary>
    public Guid? EndedByAgentTokenId { get; set; }

    /// <summary>Closed by undoing agents' changes (W-14.7).</summary>
    public bool IsEndedByAgentUndo { get; set; }
}

/// <summary>A row whose start and end can each be an agent's or an unwind's (links and version labels, W-14.6).</summary>
public interface IAgentLifetime : IVersioned
{
    Guid? AgentTokenId { get; set; }
    bool IsAgentUndo { get; set; }
    Guid? EndedByAgentTokenId { get; set; }
    bool IsEndedByAgentUndo { get; set; }
}

/// <summary><c>UniverseSettings</c>: versioned key/value (A.9 lists the keys).</summary>
public class UniverseSetting : IVersioned
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }
    public required string Key { get; set; }

    /// <summary>Invariant-culture string.</summary>
    public required string Value { get; set; }

    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }
}

/// <summary>A row of <c>TagPalette</c>: one slot's color (F-70, F-72).</summary>
public class TagPaletteEntry : IVersioned
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>0–9.</summary>
    public int Slot { get; set; }

    public required string ColorHex { get; set; }
    public string? Label { get; set; }
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }
}
