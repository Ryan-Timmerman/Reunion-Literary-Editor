using ReunionLiterary.Core.Protection;

namespace ReunionLiterary.Core.Access;

/// <summary>
/// The user an operation runs as. Every data service takes one, so attribution (<c>EditedBy</c>),
/// access checks and, later, the user's keys (A.13 rule 6) all come from one place.
/// Local apps have one local user; the web host supplies the signed-in user (Phase 6).
/// Background jobs run as the user who asked for them (A.11).
/// </summary>
public interface ICurrentUser
{
    Guid UserId { get; }

    /// <summary>
    /// Server administrator (W-02). In local apps the one local user administers their own database,
    /// so local hosts set this to true (it lets them delete universes, A.4).
    /// </summary>
    bool IsServerAdmin { get; }

    /// <summary>The user's universe keys for this session. Empty until F-112.</summary>
    IUserKeyRing KeyRing { get; }

    /// <summary>True for a visitor who hasn't signed in (<see cref="GuestAccount"/>): read-only, and nothing personal is saved.</summary>
    bool IsGuest => UserId == GuestAccount.UserId;

    /// <summary>
    /// The access token an agent signed in with (W-14), or null for a person. An agent acts as <see cref="UserId"/> with its role
    /// capped (<see cref="AgentRules"/>), is never a server administrator, and its revisions record the token (W-14.6).
    /// </summary>
    Guid? AgentTokenId => null;
}

/// <summary>A user fixed when it's created: the local app's user, a test user, or a job's requester.</summary>
public sealed class FixedCurrentUser(Guid userId, bool isServerAdmin = false) : ICurrentUser
{
    public Guid UserId { get; } = userId;
    public bool IsServerAdmin { get; } = isServerAdmin;
    public IUserKeyRing KeyRing { get; } = EmptyUserKeyRing.Instance;
}
