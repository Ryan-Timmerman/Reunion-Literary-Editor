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

    /// <summary>
    /// What a server administrator sees instead of the universe's name (Q-12). The name is on the root node's revisions,
    /// a content table that RLS hides from admins and that encryption (F-112) would protect, so admins get this separate
    /// label, which the owner chooses (blank by default for encrypted universes). Null means "show only the ID".
    /// It is not content: it is stored as written and never encrypted.
    /// </summary>
    public string? AdminLabel { get; set; }

    /// <summary>
    /// The version of the search text pipeline (<c>SearchText</c>) this universe's search index was written with; 0 for an index written
    /// before the pipeline changed, or none. A start-up pass rebuilds the index of every universe below the current version (A.8).
    /// </summary>
    public int SearchIndexVersion { get; set; }

    /// <summary>
    /// Bumped by every edit of the universe's structure. An editor saves with the version it loaded, and a mismatch means
    /// someone else changed the structure meanwhile (A.12, "Decided in Phase 8 planning").
    /// </summary>
    public int StructureVersion { get; set; }
}
