namespace ReunionLiterary.Core.Access;

/// <summary>Who a grant is for (A.2 <c>UniverseGrants.AudienceType</c>). Stored as integers: never renumber.</summary>
public enum GrantAudienceType
{
    User = 0,
    Group = 1,
    Everyone = 2,

    /// <summary>Anyone at all, signed in or not (the built-in guest account stands in for visitors who aren't). Read-only: Viewer, never more.</summary>
    Global = 3,
}

/// <summary>A user's role in a group (A.2 <c>GroupMemberships.Role</c>). Stored as integers: never renumber.</summary>
public enum GroupRole
{
    Member = 0,
    GroupAdmin = 1,
}

/// <summary>
/// One current grant of a universe (A.2). <see cref="Role"/> is <see cref="UniverseRole.None"/> (a block, meaningful
/// only for a user grant) through <see cref="UniverseRole.Manager"/>; ownership is never a grant.
/// </summary>
public readonly record struct GrantEntry(GrantAudienceType Audience, Guid? AudienceId, UniverseRole Role)
{
    /// <summary>Whether the grant is well formed: an ID for users and groups, none for Everyone or Global, no Owner role, and only Viewer for Global.</summary>
    public bool IsValid =>
        Role is >= UniverseRole.None and <= UniverseRole.Manager
        && (Audience is GrantAudienceType.Everyone or GrantAudienceType.Global ? AudienceId is null : AudienceId is { } id && id != Guid.Empty)
        && (Role != UniverseRole.None || Audience == GrantAudienceType.User)
        && (Audience != GrantAudienceType.Global || Role == UniverseRole.Viewer);
}

/// <summary>Where a user's effective role came from (W-03.4), for the access explainer (W-03.7).</summary>
public enum AccessSource
{
    /// <summary>No rule gave the user any access.</summary>
    NoAccess,

    /// <summary>Rule 1: the user owns the universe.</summary>
    Owner,

    /// <summary>Rule 2: a grant to the user.</summary>
    UserGrant,

    /// <summary>Rule 3: the highest group grant.</summary>
    GroupGrant,

    /// <summary>Rule 3: the grant to everyone.</summary>
    EveryoneGrant,

    /// <summary>Rule 3: the global (public, read-only) grant.</summary>
    GlobalGrant,
}

/// <summary>A user's effective role in a universe and where it came from.</summary>
/// <param name="Role">The role; <see cref="UniverseRole.None"/> means no access.</param>
/// <param name="Source">Which rule decided it.</param>
/// <param name="GroupIds">For <see cref="AccessSource.GroupGrant"/>, the groups whose grants gave that role.</param>
public sealed record EffectiveAccess(UniverseRole Role, AccessSource Source, IReadOnlyList<Guid> GroupIds)
{
    /// <summary>No access.</summary>
    public static EffectiveAccess None { get; } = new(UniverseRole.None, AccessSource.NoAccess, []);

    /// <summary>Whether the user can open the universe at all.</summary>
    public bool CanRead => Role >= UniverseRole.Viewer;
}

/// <summary>
/// The one rule for a user's role in a universe (W-03.4). The app's access service, the recompute of
/// <c>UniverseAccess</c> and the tests all use it, and the SQL recompute (A.11) is checked against it.
/// </summary>
public static class AccessRules
{
    /// <summary>
    /// Works out the user's effective role. <paramref name="grants"/> are the universe's current grants and
    /// <paramref name="userGroupIds"/> the groups the user belongs to now.
    /// </summary>
    /// <remarks>
    /// The guest account (<see cref="GuestAccount.UserId"/>) is every visitor who hasn't signed in, so it is read-only whatever
    /// the rows say: it gets Viewer from a Global grant and nothing else, never ownership, its own grant, a group's or Everyone's.
    /// 1. The owner is always Owner. 2. Otherwise a grant to the user wins, even if lower than a group's or
    /// Everyone's, and a user grant of None blocks access. 3. Otherwise the highest of the user's group grants
    /// and the Everyone grant. 4. Otherwise nothing.
    /// </remarks>
    public static EffectiveAccess Effective(
        Guid ownerUserId, Guid userId, IEnumerable<GrantEntry> grants, IReadOnlySet<Guid> userGroupIds)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(userGroupIds);
        if (userId == GuestAccount.UserId)
        {
            return grants.Any(g => g.IsValid && g.Audience == GrantAudienceType.Global)
                ? new EffectiveAccess(UniverseRole.Viewer, AccessSource.GlobalGrant, [])
                : EffectiveAccess.None;
        }

        if (userId == ownerUserId)
        {
            return new EffectiveAccess(UniverseRole.Owner, AccessSource.Owner, []);
        }

        var best = UniverseRole.None;
        var source = AccessSource.NoAccess;
        var groups = new List<Guid>();
        foreach (var grant in grants)
        {
            if (!grant.IsValid)
            {
                continue;
            }

            switch (grant.Audience)
            {
                case GrantAudienceType.User when grant.AudienceId == userId:
                    return grant.Role == UniverseRole.None
                        ? EffectiveAccess.None
                        : new EffectiveAccess(grant.Role, AccessSource.UserGrant, []);

                case GrantAudienceType.Group when grant.AudienceId is { } groupId && userGroupIds.Contains(groupId) && grant.Role > UniverseRole.None:
                    // On a tie a group grant is named rather than Everyone's, whichever comes first.
                    if (grant.Role > best || (grant.Role == best && source is AccessSource.EveryoneGrant or AccessSource.GlobalGrant))
                    {
                        best = grant.Role;
                        source = AccessSource.GroupGrant;
                        groups.Clear();
                    }

                    if (grant.Role == best && source == AccessSource.GroupGrant)
                    {
                        groups.Add(groupId);
                    }

                    break;

                case GrantAudienceType.Everyone when grant.Role > best:
                    best = grant.Role;
                    source = AccessSource.EveryoneGrant;
                    groups.Clear();
                    break;

                case GrantAudienceType.Global when grant.Role > best:
                    best = UniverseRole.Viewer;
                    source = AccessSource.GlobalGrant;
                    groups.Clear();
                    break;
            }
        }

        return best == UniverseRole.None ? EffectiveAccess.None : new EffectiveAccess(best, source, groups);
    }
}
