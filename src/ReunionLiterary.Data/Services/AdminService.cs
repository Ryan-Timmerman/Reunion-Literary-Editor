using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// The server administrator's view (W-03.6, W-03.7): every universe's metadata, owner and sharing, the users, a per-user access
/// report and the audit logs. It never reads content: a universe's name is replaced by the label its owner chose (Q-12), and to
/// read a universe the administrator must grant themselves a role, which is recorded.
/// </summary>
public sealed class AdminService(DataServiceDependencies deps) : AccessServiceBase(deps)
{
    /// <summary>Every universe with its owner and grants. Administrators only.</summary>
    public async Task<IReadOnlyList<AdminUniverseInfo>> ListUniversesAsync(CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var universes = await db.Universes.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Current().ToListAsync(ct).ConfigureAwait(false);
        var names = await SharingService.AudienceNamesAsync(
            db, grants.Select(g => (g.AudienceType, g.AudienceId)).Concat(universes.Select(u => (GrantAudienceType.User, (Guid?)u.OwnerUserId))), ct).ConfigureAwait(false);
        return [.. universes
            .Select(u => new AdminUniverseInfo(
                u.Id, u.AdminLabel, u.OwnerUserId, names[(GrantAudienceType.User, u.OwnerUserId)], u.CreatedAt, u.ArchivedAt,
                [.. grants.Where(g => g.UniverseId == u.Id).Select(g => new GrantInfo(
                    g.Id, g.AudienceType, g.AudienceId, names[(g.AudienceType, g.AudienceId)], g.Role, g.IsAdminSelfGrant, g.ValidFrom, g.EditedBy))]))
            .OrderBy(u => u.AdminLabel ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ThenBy(u => u.Id)];
    }

    /// <summary>Every account (not the guest) with the groups they belong to. Administrators and group administrators (who add members).</summary>
    public async Task<IReadOnlyList<UserInfo>> ListUsersAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (!IsAdmin && !await db.Set<GroupMembership>().AnyAsync(m => m.UserId == UserId && m.Role == GroupRole.GroupAdmin && m.ValidTo == null, ct).ConfigureAwait(false))
        {
            throw new UniverseAccessDeniedException("Only a server administrator or a group administrator can list users.");
        }

        var users = await db.Users.AsNoTracking().Where(u => u.Id != GuestAccount.UserId).ToListAsync(ct).ConfigureAwait(false);
        var memberships = await db.Set<GroupMembership>().AsNoTracking().Current()
            .Join(db.Set<Group>().AsNoTracking(), m => m.GroupId, g => g.Id, (m, g) => new { m.UserId, g.Name }).ToListAsync(ct).ConfigureAwait(false);
        return [.. users
            .Select(u => new UserInfo(u.Id, u.DisplayName, u.CreatedAt, [.. memberships.Where(m => m.UserId == u.Id).Select(m => m.Name).Order(StringComparer.CurrentCultureIgnoreCase)]))
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Everything one user can reach, with their role in each (W-03.7). Administrators only.</summary>
    public async Task<IReadOnlyList<UserAccessEntry>> GetUserReportAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureUserExistsAsync(db, userId, ct).ConfigureAwait(false);
        var rows = await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UserId == userId)
            .Join(db.Universes.AsNoTracking(), r => r.UniverseId, u => u.Id, (r, u) => new { r.Role, u.Id, u.AdminLabel, u.OwnerUserId })
            .Join(db.Users.AsNoTracking(), x => x.OwnerUserId, o => o.Id, (x, o) => new UserAccessEntry(x.Id, x.AdminLabel, x.Role, o.DisplayName))
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderBy(r => r.AdminLabel ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.UniverseId)];
    }

    /// <summary>The audit log of every grant on the server, newest first (W-03.6, W-03.7). Administrators only.</summary>
    public async Task<IReadOnlyList<GrantHistoryEntry>> GetGrantLogAsync(int take = 200, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var grants = await db.Set<UniverseGrant>().AsNoTracking().OrderByDescending(g => g.ValidFrom).Take(take).ToListAsync(ct).ConfigureAwait(false);
        var names = await SharingService.AudienceNamesAsync(
            db, grants.Select(g => (g.AudienceType, g.AudienceId)).Concat(grants.Select(g => (GrantAudienceType.User, (Guid?)g.EditedBy))), ct).ConfigureAwait(false);
        return [.. grants.Select(g => new GrantHistoryEntry(
            g.Id, g.AudienceType, g.AudienceId, names[(g.AudienceType, g.AudienceId)], g.Role, g.IsAdminSelfGrant, g.ValidFrom, g.ValidTo,
            g.EditedBy, names[(GrantAudienceType.User, g.EditedBy)]))];
    }

    /// <summary>The audit log of group memberships, newest first. Administrators only.</summary>
    public async Task<IReadOnlyList<MembershipHistoryEntry>> GetMembershipLogAsync(int take = 200, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.Set<GroupMembership>().AsNoTracking().OrderByDescending(m => m.ValidFrom).Take(take).ToListAsync(ct).ConfigureAwait(false);
        var userIds = rows.Select(m => m.UserId).Concat(rows.Select(m => m.EditedBy)).Distinct().ToList();
        var groupIds = rows.Select(m => m.GroupId).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct).ConfigureAwait(false);
        var groups = await db.Set<Group>().AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct).ConfigureAwait(false);
        return [.. rows.Select(m => new MembershipHistoryEntry(
            m.GroupId, groups.GetValueOrDefault(m.GroupId, "(unknown group)"), m.UserId, users.GetValueOrDefault(m.UserId, "(unknown user)"),
            m.Role, m.ValidFrom, m.ValidTo, m.EditedBy, users.GetValueOrDefault(m.EditedBy, "(unknown user)")))];
    }

    /// <summary>How many universes a user owns: what must be transferred before the account can go (W-02.6). Administrators only.</summary>
    public async Task<int> CountOwnedUniversesAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await db.Universes.CountAsync(u => u.OwnerUserId == userId, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Ends a user's access (W-02.6): closes their group memberships and the grants made to them, and recomputes what they can
    /// reach. Refused while they still own a universe, so none is left without an owner. The <c>Users</c> row stays, for attribution.
    /// </summary>
    public async Task RetireUserAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        if (userId == UserId)
        {
            throw new DataException(DataErrorCode.Invalid, "You can't remove your own account.");
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        // Locks in the one order everything uses: everyone, then groups by ID, then universes (inside the recompute).
        await LockAudienceAsync(db, null, ct).ConfigureAwait(false);
        var groupIds = await db.Set<GroupMembership>().AsNoTracking().Current().Where(m => m.UserId == userId)
            .Select(m => m.GroupId).Distinct().OrderBy(id => id).ToListAsync(ct).ConfigureAwait(false);
        foreach (var groupId in groupIds)
        {
            await LockAudienceAsync(db, groupId, ct).ConfigureAwait(false);
        }

        if (!await db.Users.AnyAsync(u => u.Id == userId, ct).ConfigureAwait(false))
        {
            throw NotFound("user", userId);
        }

        if (await db.Universes.AnyAsync(u => u.OwnerUserId == userId, ct).ConfigureAwait(false))
        {
            throw new DataException(DataErrorCode.Invalid, "This user still owns universes. Transfer them to someone else first.");
        }

        var memberships = await db.Set<GroupMembership>().AsNoTracking().Current().Where(m => m.UserId == userId).ToListAsync(ct).ConfigureAwait(false);
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Current()
            .Where(g => g.AudienceType == GrantAudienceType.User && g.AudienceId == userId).ToListAsync(ct).ConfigureAwait(false);
        var now = WriteTime(memberships.Select(m => m.ValidFrom).Concat(grants.Select(g => g.ValidFrom)));
        foreach (var membership in memberships)
        {
            await CloseAsync(db.Set<GroupMembership>(), membership.Id, now, ct).ConfigureAwait(false);
        }

        foreach (var grant in grants)
        {
            await CloseAsync(db.Set<UniverseGrant>(), grant.Id, now, ct).ConfigureAwait(false);
        }

        // Held until commit, so a design being saved is either deleted below or sees the account removed (W-14.12).
        await db.LockDesignsAsync(userId, ct).ConfigureAwait(false);

        // Marked removed before the recompute, which then gives them no access even from Everyone (W-02.6).
        await db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => EF.Property<DateTime?>(u, AccessModel.RetiredAt), (DateTime?)now), ct).ConfigureAwait(false);
        await db.DeleteRemovedDesignsAsync(userId, ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeUserAsync(db, userId, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
    }

    /// <summary>
    /// Ends the design share codes of an account being disabled (W-14.12). Its designs stay, since it can be enabled again.
    /// </summary>
    public async Task EndDesignSharesAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await db.EndDesignSharesAsync(userId, ct).ConfigureAwait(false);
    }
}
