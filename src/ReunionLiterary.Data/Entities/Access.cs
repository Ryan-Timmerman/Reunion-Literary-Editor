using ReunionLiterary.Core.Access;

namespace ReunionLiterary.Data.Entities;

// The server-only access-control tables (A.2 "Access control"). They are in the PostgreSQL model only: the local
// apps' databases and universe downloads don't have them (A.10), so there are no DbSet properties on the shared
// context; services reach them with db.Set<T>() and so only work on the server.

/// <summary><c>Groups</c> (W-02.2): named sets of users that universes are shared with. They own nothing.</summary>
public class Group
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
}

/// <summary><c>GroupMemberships</c>: versioned, so joining, leaving and promotions are audited (W-02.3).</summary>
public class GroupMembership : IVersioned
{
    public Guid Id { get; set; }
    public Guid GroupId { get; set; }
    public Guid UserId { get; set; }
    public GroupRole Role { get; set; }
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }
}

/// <summary><c>UniverseGrants</c>: versioned, so the history is the access audit log (W-03.6).</summary>
public class UniverseGrant : IVersioned
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }
    public GrantAudienceType AudienceType { get; set; }

    /// <summary>The user or group; null for Everyone.</summary>
    public Guid? AudienceId { get; set; }

    /// <summary>None (a block, for user grants only), Viewer, Editor or Manager.</summary>
    public UniverseRole Role { get; set; }

    /// <summary>Set when a server admin grants themselves access (W-03.6), so an audit can find these.</summary>
    public bool IsAdminSelfGrant { get; set; }

    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }
}

/// <summary>
/// <c>UniverseAccess</c>: derived and not versioned. The effective role of every user for every universe they can
/// reach, after the W-03.4 rule; recomputed in the transaction of whatever changed it. The app's access service, the
/// RLS policies and the explainer all read it, so they can't disagree.
/// </summary>
public class UniverseAccessRow
{
    public Guid UserId { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Viewer … Owner. A user with no access has no row.</summary>
    public UniverseRole Role { get; set; }
}

/// <summary>
/// <c>UniverseOwnerChanges</c>: an append-only record of every change of owner (W-03.1), because <c>Universes</c> isn't versioned. An
/// administrator who makes themselves the owner gets access to the content without a grant, so that is recorded here with
/// <see cref="IsAdminSelfGrant"/> exactly as a self-grant is (W-03.6). Not a foreign key to <c>Universes</c>: it outlives the universe.
/// </summary>
public class UniverseOwnerChange
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }
    public Guid PreviousOwnerId { get; set; }
    public Guid NewOwnerId { get; set; }
    public Guid ChangedBy { get; set; }
    public DateTime ChangedAt { get; set; }

    /// <summary>Set when a server administrator became the owner, so an audit can find these.</summary>
    public bool IsAdminSelfGrant { get; set; }
}

/// <summary>What an <see cref="Invite"/> link does when it is used.</summary>
public enum InviteKind
{
    /// <summary>Creates an account (W-02.4).</summary>
    Invite = 0,

    /// <summary>Sets a new password for <see cref="Invite.TargetUserId"/> (W-02.5).</summary>
    PasswordReset = 1,
}

/// <summary><c>Invites</c>: single-use, expiring links (W-02.4). Only a hash of the token is stored.</summary>
public class Invite
{
    public Guid Id { get; set; }

    /// <summary>Not in A.2's first draft: an account invite or a password-reset link (W-02.5).</summary>
    public InviteKind Kind { get; set; }

    /// <summary>For a password reset, the account it resets; null for an account invite.</summary>
    public Guid? TargetUserId { get; set; }

    public required string TokenHash { get; set; }

    /// <summary>A JSON list of <c>{GroupId, Role}</c> applied on redemption; "[]" for none.</summary>
    public required string GroupAssignments { get; set; }

    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTime? UsedAt { get; set; }
    public Guid? UsedBy { get; set; }
}

/// <summary><c>ServerSettings</c>: versioned key/value, like <c>UniverseSettings</c> without the universe.</summary>
public class ServerSetting : IVersioned
{
    public Guid Id { get; set; }
    public required string Key { get; set; }
    public required string Value { get; set; }
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }
}

/// <summary>
/// <c>AgentTokens</c> (W-14.2): a user's personal access token for an agent. Only a hash of the token is stored; it is shown once.
/// Never deleted, because revisions name it (W-14.6): revoking sets <see cref="RevokedAt"/>.
/// </summary>
public class AgentToken
{
    public Guid Id { get; set; }

    /// <summary>The user the agent acts as.</summary>
    public Guid UserId { get; set; }

    /// <summary>The name its user gave it, shown in history ("via agent: name").</summary>
    public required string Name { get; set; }

    public required string TokenHash { get; set; }

    /// <summary>The highest role the agent has: Viewer or Editor (W-14.4).</summary>
    public UniverseRole RoleCap { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? RevokedBy { get; set; }
}

/// <summary>
/// <c>UniverseAgentAccess</c> (W-14.3): versioned, so the history shows who asked for agent access, who approved or revoked it, and when.
/// The current row decides; no row is <see cref="AgentAccessState.Off"/>.
/// </summary>
public class UniverseAgentAccess : IVersioned
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }
    public AgentAccessState State { get; set; }
    public DateTime ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public Guid EditedBy { get; set; }
}

/// <summary>
/// <c>AgentPurges</c> (W-14.7): an append-only record of every purge of agent revisions, which is the one place history is deleted.
/// Counts and times only, never content. Not a foreign key to <c>Universes</c>, like <see cref="UniverseOwnerChange"/>.
/// </summary>
public class AgentPurge
{
    public Guid Id { get; set; }
    public Guid UniverseId { get; set; }

    /// <summary>Agent revisions from this time on were purged.</summary>
    public DateTime Since { get; set; }

    public DateTime PurgedAt { get; set; }
    public Guid PurgedBy { get; set; }
    public int NodeRevisionCount { get; set; }
    public int DocumentRevisionCount { get; set; }

    /// <summary>Nodes an agent made after <see cref="Since"/> and nobody else touched, removed with their revisions.</summary>
    public int NodeCount { get; set; }

    /// <summary>Items left alone because a person changed them after the agent did.</summary>
    public int SkippedCount { get; set; }
    public int LinkCount { get; set; }
    public int LabelCount { get; set; }
}

/// <summary>
/// <c>StructureDesigns</c> (W-14.12): a proposed structure saved in one user's account, usually by their agent, for them to review and
/// create a universe from. Its owner alone reads and writes it, administrators included (A.11). It holds a structure and its name, not
/// universe content, so it isn't protected like content (A.13), as templates aren't. Not a foreign key to <c>Universes</c>: deleting the
/// universe it made leaves the record.
/// </summary>
public class StructureDesign
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>The agent token that saved it last; null if a person did.</summary>
    public Guid? AgentTokenId { get; set; }

    public required string Name { get; set; }
    public required string Description { get; set; }

    /// <summary>A <c>UniverseStructure</c> as JSON.</summary>
    public required string Definition { get; set; }

    public int DefinitionVersion { get; set; }

    /// <summary>Starts at 1 and is bumped by each save: the conflict check.</summary>
    public int Version { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>When a universe was created from it; null while unused.</summary>
    public DateTime? UsedAt { get; set; }

    public Guid? UniverseId { get; set; }

    /// <summary>The hash of the live share code (see <c>InviteService.Hash</c>); null if none. The code itself is never stored.</summary>
    public string? ShareHash { get; set; }

    public DateTime? ShareExpiresAt { get; set; }
}
