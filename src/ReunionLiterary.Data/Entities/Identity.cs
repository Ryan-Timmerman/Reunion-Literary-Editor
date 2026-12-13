namespace ReunionLiterary.Data.Entities;

/// <summary><c>Users</c> (A.2): minimal identity for attribution. Sign-in data is server-only (Phase 6).</summary>
public class User
{
    public Guid Id { get; set; }
    public required string DisplayName { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary><c>Universes</c> (A.2). The universe's name and description live on its root node's revisions.</summary>
public class Universe
{
    public Guid Id { get; set; }
    public Guid OwnerUserId { get; set; }

    /// <summary>
    /// The root node (system type <c>universe</c>). A plain column, not a foreign key: the root
    /// node refers back to this row, and both are inserted in one transaction.
    /// </summary>
    public Guid RootNodeId { get; set; }

    /// <summary>Information only; no foreign key (templates may be archived; downloads don't carry them).</summary>
    public Guid? CreatedFromTemplateId { get; set; }

    /// <summary>Information only; no foreign key.</summary>
    public Guid? CreatedFromUniverseId { get; set; }

    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }

    /// <summary>When the owner archived it (hidden from the universe list); null if it isn't archived.</summary>
    public DateTime? ArchivedAt { get; set; }

    /// <summary>Who archived it; null if it isn't archived.</summary>
    public Guid? ArchivedBy { get; set; }
}
