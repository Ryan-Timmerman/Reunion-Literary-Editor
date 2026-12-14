using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Invites and password-reset links (W-02.4, W-02.5): single-use, expiring, shown for copying so no mail server is needed.
/// Only a hash of the token is stored. Creating them takes a signed-in user; <see cref="ClaimAsync"/> and
/// <see cref="CompleteInviteAsync"/> run for someone who has no account yet, and the host calls them only after checking the token.
/// </summary>
public sealed class InviteService(DataServiceDependencies deps) : AccessServiceBase(deps)
{
    /// <summary>How long an invite lasts unless the creator says otherwise.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(7);

    /// <summary>How long a password-reset link lasts.</summary>
    public static readonly TimeSpan ResetLifetime = TimeSpan.FromDays(1);

    /// <summary>
    /// Creates an invite that gives these group roles on redemption. A server administrator can invite with any groups and roles;
    /// a group administrator only into their own groups, as plain members.
    /// </summary>
    public async Task<CreatedInvite> CreateInviteAsync(IReadOnlyList<GroupAssignment>? groups = null, TimeSpan? lifetime = null, CancellationToken ct = default)
    {
        var assignments = groups ?? [];
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        if (!IsAdmin)
        {
            if (assignments.Count == 0)
            {
                throw new UniverseAccessDeniedException("Only a server administrator can invite someone with no group.");
            }

            foreach (var assignment in assignments)
            {
                await RequireGroupAdminAsync(db, assignment.GroupId, ct).ConfigureAwait(false);
                if (assignment.Role != GroupRole.Member)
                {
                    throw new UniverseAccessDeniedException("Only a server administrator can invite someone as a group administrator.");
                }
            }
        }

        var groupIds = assignments.Select(a => a.GroupId).Distinct().ToList();
        if (await db.Set<Group>().CountAsync(g => groupIds.Contains(g.Id), ct).ConfigureAwait(false) != groupIds.Count)
        {
            throw new DataException(DataErrorCode.NotFound, "One of the groups doesn't exist.");
        }

        return await AddAsync(db, InviteKind.Invite, null, assignments, lifetime ?? DefaultLifetime, ct).ConfigureAwait(false);
    }

    /// <summary>Creates a single-use link that lets the user set a new password (administrators only, W-02.5).</summary>
    public async Task<CreatedInvite> CreatePasswordResetAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureUserExistsAsync(db, userId, ct).ConfigureAwait(false);
        return await AddAsync(db, InviteKind.PasswordReset, userId, [], ResetLifetime, ct).ConfigureAwait(false);
    }

    /// <summary>The links the user made (all of them for an administrator), newest first, used and expired ones included.</summary>
    public async Task<IReadOnlyList<InviteInfo>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.Set<Invite>().AsNoTracking().Where(i => IsAdmin || i.CreatedBy == UserId).ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderByDescending(i => i.CreatedAt).Select(ToInfo)];
    }

    /// <summary>Withdraws a link that hasn't been used, by making it expire now. Its creator or an administrator.</summary>
    public async Task RevokeAsync(Guid inviteId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var now = WriteTime();
        var revoked = await db.Set<Invite>().Where(i => i.Id == inviteId && i.UsedAt == null && (IsAdmin || i.CreatedBy == UserId))
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, now), ct).ConfigureAwait(false);
        if (revoked == 0)
        {
            throw NotFound("invite", inviteId);
        }
    }

    /// <summary>
    /// The link a token belongs to if it can still be used, without using it (to show the sign-up page). Null if the token is
    /// unknown, used or expired.
    /// </summary>
    public async Task<InviteInfo?> PeekAsync(string token, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        var hash = Hash(token);
        var now = WriteTime();
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        var invite = await db.Set<Invite>().AsNoTracking().SingleOrDefaultAsync(i => i.TokenHash == hash && i.UsedAt == null && i.ExpiresAt > now, ct).ConfigureAwait(false);
        return invite is null ? null : ToInfo(invite);
    }

    /// <summary>
    /// Uses up a token (W-02.4): marks it used if it is still unused and unexpired, in one statement, so two people clicking the
    /// same link can't both get an account. Null if it can't be used. Who used it is recorded by <see cref="CompleteInviteAsync"/>
    /// (the account doesn't exist yet, and <c>UsedBy</c> points at one).
    /// </summary>
    public async Task<InviteInfo?> ClaimAsync(string token, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        var hash = Hash(token);
        var now = WriteTime();
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        var claimed = await db.Set<Invite>().Where(i => i.TokenHash == hash && i.UsedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, (DateTime?)now), ct).ConfigureAwait(false);
        if (claimed != 1)
        {
            return null;
        }

        return ToInfo(await db.Set<Invite>().AsNoTracking().SingleAsync(i => i.TokenHash == hash, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Gives a claimed token back, because making the account failed after it was used up. Only a claim that was never completed
    /// (<c>UsedBy</c> is empty): a link that made an account or reset a password stays used.
    /// </summary>
    public async Task ReleaseAsync(Guid inviteId, CancellationToken ct = default)
    {
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        await db.Set<Invite>().Where(i => i.Id == inviteId && i.UsedBy == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedAt, (DateTime?)null), ct).ConfigureAwait(false);
    }

    /// <summary>Records who a used reset link was for, which also stops <see cref="ReleaseAsync"/> from giving it back.</summary>
    public async Task MarkCompletedAsync(Guid inviteId, Guid userId, CancellationToken ct = default)
    {
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        await db.Set<Invite>().Where(i => i.Id == inviteId && i.UsedBy == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedBy, (Guid?)userId), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes every unused link that targets this user (a password reset) or that they made (invites) expire now. Called when an
    /// account is disabled, removed or loses its administrator role, so a link made before can't be used after (W-02.5, W-02.6).
    /// Administrators only.
    /// </summary>
    public async Task ExpireLinksOfAsync(Guid userId, CancellationToken ct = default)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var now = WriteTime();
        await db.Set<Invite>().Where(i => i.UsedAt == null && i.ExpiresAt > now && (i.TargetUserId == userId || i.CreatedBy == userId))
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ExpiresAt, now), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// The data half of an account's creation (W-02.4): the <c>Users</c> row, the group memberships the invite carried, and
    /// the access of everything shared with those groups or with everyone, in one transaction. The host calls it after
    /// making the sign-in account with <paramref name="userId"/>, and passes the invite <see cref="ClaimAsync"/> returned.
    /// </summary>
    public async Task CompleteInviteAsync(InviteInfo invite, Guid userId, string displayName, bool creatorIsServerAdmin, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(invite);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        if (invite.Kind != InviteKind.Invite)
        {
            throw new DataException(DataErrorCode.Invalid, "That invite doesn't make this account.");
        }

        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        // Locks in the one order everything uses: everyone, then the groups by ID, then universes (inside the recompute).
        await LockAudienceAsync(db, null, ct).ConfigureAwait(false);
        foreach (var groupId in invite.Groups.Select(g => g.GroupId).Distinct().Order())
        {
            await LockAudienceAsync(db, groupId, ct).ConfigureAwait(false);
        }

        var now = WriteTime();
        db.Users.Add(new User { Id = userId, DisplayName = displayName.Trim(), CreatedAt = now });
        await SaveAsync(db, ct).ConfigureAwait(false);

        // Groups an administrator has since deleted or that the invite names wrongly are skipped, not fatal. A group administrator's
        // invite counts only for groups they still administer, as plain members: demoting them takes back what they handed out.
        var groupIds = invite.Groups.Select(g => g.GroupId).ToList();
        var existingGroups = await db.Set<Group>().AsNoTracking().Where(g => groupIds.Contains(g.Id)).Select(g => g.Id).ToListAsync(ct).ConfigureAwait(false);
        var creatorAdministers = creatorIsServerAdmin
            ? existingGroups
            : await db.Set<GroupMembership>().AsNoTracking().Current()
                .Where(m => m.UserId == invite.CreatedBy && m.Role == GroupRole.GroupAdmin && groupIds.Contains(m.GroupId))
                .Select(m => m.GroupId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var assignment in invite.Groups.Where(a => existingGroups.Contains(a.GroupId)
                     && (creatorIsServerAdmin || (creatorAdministers.Contains(a.GroupId) && a.Role == GroupRole.Member))))
        {
            db.Set<GroupMembership>().Add(new GroupMembership
            {
                Id = NewId(), GroupId = assignment.GroupId, UserId = userId, Role = assignment.Role, ValidFrom = now, EditedBy = invite.CreatedBy,
            });
        }

        await SaveAsync(db, ct).ConfigureAwait(false);
        await db.Set<Invite>().Where(i => i.Id == invite.Id).ExecuteUpdateAsync(s => s.SetProperty(i => i.UsedBy, (Guid?)userId), ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeUserAsync(db, userId, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
    }

    /// <summary>A new random token and its hash. The token goes in the link; only the hash is stored.</summary>
    public static (string Token, string Hash) NewToken()
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (token, Hash(token));
    }

    /// <summary>The stored form of a token: SHA-256 as lowercase hex.</summary>
    public static string Hash(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
    }

    private async Task<CreatedInvite> AddAsync(
        ReunionDbContext db, InviteKind kind, Guid? target, IReadOnlyList<GroupAssignment> groups, TimeSpan lifetime, CancellationToken ct)
    {
        var (token, hash) = NewToken();
        var now = WriteTime();
        var invite = new Invite
        {
            Id = NewId(),
            Kind = kind,
            TargetUserId = target,
            TokenHash = hash,
            GroupAssignments = JsonSerializer.Serialize(groups.Select(g => new StoredAssignment(g.GroupId, (int)g.Role)).ToList()),
            ExpiresAt = now + lifetime,
            CreatedAt = now,
            CreatedBy = UserId,
        };
        db.Set<Invite>().Add(invite);
        await SaveAsync(db, ct).ConfigureAwait(false);
        return new CreatedInvite(ToInfo(invite), token);
    }

    private static InviteInfo ToInfo(Invite i) => new(
        i.Id, i.Kind, i.TargetUserId,
        [.. (JsonSerializer.Deserialize<List<StoredAssignment>>(i.GroupAssignments) ?? []).Select(a => new GroupAssignment(a.GroupId, (GroupRole)a.Role))],
        i.ExpiresAt, i.CreatedAt, i.CreatedBy, i.UsedAt, i.UsedBy);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed record StoredAssignment(Guid GroupId, int Role);
}
