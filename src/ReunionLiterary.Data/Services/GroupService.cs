using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Groups and their members (W-02.2, W-02.3). A group is an audience a universe can be shared with; it owns nothing. Server
/// administrators manage every group, a group administrator manages theirs. Joining, leaving and promotions are versioned rows,
/// and each recomputes the access of the universes shared with the group in the same transaction.
/// </summary>
public sealed class GroupService(DataServiceDependencies deps) : AccessServiceBase(deps)
{
    /// <summary>Creates a group (administrators only).</summary>
    public async Task<GroupInfo> CreateAsync(string name, string description = "", CancellationToken ct = default)
    {
        RequireAdmin();
        var trimmed = RequireName(name);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureNameFreeAsync(db, trimmed, except: null, ct).ConfigureAwait(false);
        var group = new Group { Id = NewId(), Name = trimmed, Description = description ?? string.Empty, CreatedAt = WriteTime(), CreatedBy = UserId };
        db.Set<Group>().Add(group);
        await SaveAsync(db, ct).ConfigureAwait(false);
        return new GroupInfo(group.Id, group.Name, group.Description, 0, null);
    }

    /// <summary>Renames a group or changes its description (administrators only).</summary>
    public async Task UpdateAsync(Guid groupId, string name, string description, CancellationToken ct = default)
    {
        RequireAdmin();
        var trimmed = RequireName(name);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureNameFreeAsync(db, trimmed, groupId, ct).ConfigureAwait(false);
        var group = await db.Set<Group>().SingleOrDefaultAsync(g => g.Id == groupId, ct).ConfigureAwait(false) ?? throw NotFound("group", groupId);
        group.Name = trimmed;
        group.Description = description ?? string.Empty;
        await SaveAsync(db, ct).ConfigureAwait(false);
    }

    /// <summary>The groups the user can see: every group for an administrator, otherwise the ones they belong to.</summary>
    public async Task<IReadOnlyList<GroupInfo>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var mine = await db.Set<GroupMembership>().AsNoTracking().Current().Where(m => m.UserId == UserId)
            .ToDictionaryAsync(m => m.GroupId, m => m.Role, ct).ConfigureAwait(false);
        var groups = await db.Set<Group>().AsNoTracking().Where(g => IsAdmin || mine.Keys.Contains(g.Id)).ToListAsync(ct).ConfigureAwait(false);
        // Through a function: a plain member can read only their own membership under the policies (A.11), so they would count 1.
        var counts = (await db.Database.SqlQuery<CountRow>($"SELECT out_group AS \"GroupId\", out_count AS \"Count\" FROM reunion_group_member_counts()")
            .ToListAsync(ct).ConfigureAwait(false)).ToDictionary(c => c.GroupId, c => c.Count);
        return [.. groups
            .Select(g => new GroupInfo(g.Id, g.Name, g.Description, counts.GetValueOrDefault(g.Id), mine.TryGetValue(g.Id, out var role) ? role : null))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The group's members (administrators and the group's own administrators).</summary>
    public async Task<IReadOnlyList<GroupMemberInfo>> GetMembersAsync(Guid groupId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await RequireGroupAdminAsync(db, groupId, ct).ConfigureAwait(false);
        var rows = await db.Set<GroupMembership>().AsNoTracking().Current().Where(m => m.GroupId == groupId)
            .Join(db.Users.AsNoTracking(), m => m.UserId, u => u.Id, (m, u) => new GroupMemberInfo(u.Id, u.DisplayName, m.Role, m.ValidFrom))
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderBy(m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>
    /// Adds a user to the group, or changes their role in it. Administrators and the group's own administrators; a group
    /// administrator can add members but only a server administrator can make someone else a group administrator.
    /// </summary>
    public async Task AddMemberAsync(Guid groupId, Guid userId, GroupRole role = GroupRole.Member, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await RequireGroupAdminAsync(db, groupId, ct).ConfigureAwait(false);
        if (role == GroupRole.GroupAdmin && !IsAdmin)
        {
            throw new UniverseAccessDeniedException("Only a server administrator can make someone a group administrator.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAudienceAsync(db, groupId, ct).ConfigureAwait(false);
        if (!await db.Set<Group>().AnyAsync(g => g.Id == groupId, ct).ConfigureAwait(false))
        {
            throw NotFound("group", groupId);
        }

        await EnsureUserExistsAsync(db, userId, ct).ConfigureAwait(false);
        var existing = await db.Set<GroupMembership>().Current().SingleOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId, ct).ConfigureAwait(false);
        if (existing?.Role == role)
        {
            return;
        }

        var now = WriteTime(existing is null ? [] : [existing.ValidFrom]);
        if (existing is not null)
        {
            await CloseAsync(db.Set<GroupMembership>(), existing.Id, now, ct).ConfigureAwait(false);
            db.Entry(existing).State = EntityState.Detached;
        }

        db.Set<GroupMembership>().Add(new GroupMembership { Id = NewId(), GroupId = groupId, UserId = userId, Role = role, ValidFrom = now, EditedBy = UserId });
        await SaveAsync(db, ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeGroupAsync(db, groupId, ct).ConfigureAwait(false);

        // Joining a group that has access to a universe is a way for an administrator to read it without the audited self-grant
        // (W-03.6). A membership can't carry the flag, so it is refused: they grant themselves access in the universe's sharing.
        if (RaisesMyAccess(changes))
        {
            throw new DataException(DataErrorCode.Invalid,
                "That group has access to universes you can't open, so joining it would give you access without the recorded self-grant. Grant yourself access from the universe's sharing instead.");
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
    }

    /// <summary>
    /// Takes a user out of the group. Administrators and the group's administrators can; anyone can leave a group themselves.
    /// A user grant they have stays (W-03.4); what came through the group goes in the same transaction.
    /// </summary>
    public async Task RemoveMemberAsync(Guid groupId, Guid userId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (userId != UserId)
        {
            await RequireGroupAdminAsync(db, groupId, ct).ConfigureAwait(false);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAudienceAsync(db, groupId, ct).ConfigureAwait(false);
        var existing = await db.Set<GroupMembership>().AsNoTracking().Current()
            .SingleOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId, ct).ConfigureAwait(false);
        if (existing is null)
        {
            return;
        }

        await CloseAsync(db.Set<GroupMembership>(), existing.Id, WriteTime(existing.ValidFrom), ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeGroupAsync(db, groupId, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
    }

    private sealed class CountRow
    {
        public Guid GroupId { get; set; }
        public int Count { get; set; }
    }

    private static string RequireName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.IsNullOrWhiteSpace(name) ? throw new DataException(DataErrorCode.Invalid, "A group needs a name.") : name.Trim();
    }

    private static async Task EnsureNameFreeAsync(ReunionDbContext db, string name, Guid? except, CancellationToken ct)
    {
        if (await db.Set<Group>().AnyAsync(g => g.Name == name && g.Id != except, ct).ConfigureAwait(false))
        {
            throw new DataException(DataErrorCode.Invalid, "There is already a group with that name.");
        }
    }
}
