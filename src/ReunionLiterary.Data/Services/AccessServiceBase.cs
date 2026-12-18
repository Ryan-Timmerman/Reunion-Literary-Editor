using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Shared checks for the server's access services (sharing, groups, invites, admin tools). They need the PostgreSQL model.</summary>
public abstract class AccessServiceBase(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>A server administrator, and a person: an agent never has its user's administrator rights (W-14.4).</summary>
    protected bool IsAdmin => Deps.User.IsServerAdmin && !IsAgent;

    /// <summary>Whether an agent (W-14) is acting, rather than a person.</summary>
    protected bool IsAgent => Deps.User.AgentTokenId is not null;

    /// <summary>Refuses anyone but a server administrator (W-02.1).</summary>
    protected void RequireAdmin()
    {
        if (!IsAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can do this.");
        }
    }

    /// <summary>
    /// Allows a server administrator (who may change sharing without seeing content, W-03.6) or someone with the
    /// <see cref="UniverseRole.Manager"/> role. Checked before anything about the universe is read.
    /// </summary>
    protected async Task RequireManagerOrAdminAsync(Guid universeId, CancellationToken ct)
    {
        if (!IsAdmin)
        {
            await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        }
    }

    protected static async Task<Universe> FindUniverseAsync(ReunionDbContext db, Guid universeId, CancellationToken ct) =>
        await db.Universes.SingleOrDefaultAsync(u => u.Id == universeId, ct).ConfigureAwait(false)
        ?? throw NotFound("universe", universeId);

    /// <summary>Whether this change raised the signed-in server administrator's own access (W-03.6).</summary>
    protected bool RaisesMyAccess(IReadOnlyList<AccessChange> changes) =>
        IsAdmin && changes.Any(c => c.UserId == UserId && c.NewRole > c.OldRole);

    /// <summary>
    /// The user must be a real account that exists and isn't removed: a removed account (W-02.6) can't be given anything, and nor
    /// can the guest (W-03.5), which is every visitor who hasn't signed in: a grant, group, ownership or reset link for it would be one for them all.
    /// </summary>
    protected static async Task EnsureUserExistsAsync(ReunionDbContext db, Guid userId, CancellationToken ct)
    {
        if (userId == GuestAccount.UserId)
        {
            throw new DataException(DataErrorCode.Invalid, "Visitors who haven't signed in can only be given read access, by making the universe global.");
        }

        if (!await db.Users.AnyAsync(u => u.Id == userId && EF.Property<DateTime?>(u, AccessModel.RetiredAt) == null, ct).ConfigureAwait(false))
        {
            throw NotFound("user", userId);
        }
    }

    /// <summary>The current user's role in a group, or null if they aren't a member.</summary>
    protected async Task<GroupRole?> MyGroupRoleAsync(ReunionDbContext db, Guid groupId, CancellationToken ct) =>
        await db.Set<GroupMembership>().AsNoTracking().Current()
            .Where(m => m.GroupId == groupId && m.UserId == UserId)
            .Select(m => (GroupRole?)m.Role).SingleOrDefaultAsync(ct).ConfigureAwait(false);

    /// <summary>Allows a server administrator or an administrator of the group (W-02.3).</summary>
    protected async Task RequireGroupAdminAsync(ReunionDbContext db, Guid groupId, CancellationToken ct)
    {
        if (IsAgent || (!IsAdmin && await MyGroupRoleAsync(db, groupId, ct).ConfigureAwait(false) != GroupRole.GroupAdmin))
        {
            throw new UniverseAccessDeniedException("Only a server administrator or this group's administrator can do this.");
        }
    }
}
