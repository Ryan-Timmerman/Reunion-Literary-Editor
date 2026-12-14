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
