using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Who a universe is shared with (W-03): grants to users, groups and everyone, ownership transfer, the access explainer and
/// the grant history. Every change recomputes <c>UniverseAccess</c> in its own transaction (A.2) and, after the commit, tells
/// <see cref="AccessEvents"/> so a user who lost access is dropped at once (W-03.8). A server administrator may change any
/// sharing without seeing content; to read a universe they grant themselves a role, which is recorded as an admin self-grant (W-03.6).
/// </summary>
public sealed class SharingService(DataServiceDependencies deps, IUniverseCapabilities capabilities) : AccessServiceBase(deps)
{
    /// <summary>The universe's owner, grants and admin label. Managers, the owner and administrators only.</summary>
    public async Task<UniverseSharing> GetSharingAsync(Guid universeId, CancellationToken ct = default)
    {
        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var universe = await FindUniverseAsync(db, universeId, ct).ConfigureAwait(false);
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Current().Where(g => g.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var names = await AudienceNamesAsync(db, grants.Select(g => (g.AudienceType, g.AudienceId)).Append((GrantAudienceType.User, (Guid?)universe.OwnerUserId)), ct).ConfigureAwait(false);
        return new UniverseSharing(
            universeId,
            universe.OwnerUserId,
            names[(GrantAudienceType.User, universe.OwnerUserId)],
            universe.AdminLabel,
            [.. grants.Select(g => ToInfo(g, names)).OrderBy(g => g.AudienceType).ThenBy(g => g.AudienceName, StringComparer.CurrentCultureIgnoreCase)]);
    }

    /// <summary>
    /// Gives an audience a role, or changes the one it has (W-03.3): a user, a group (every current and future member) or
    /// <see cref="GrantAudienceType.Everyone"/>. <see cref="UniverseRole.None"/> blocks one user. Needs Manager (or a server
    /// administrator). A group must be one the caller belongs to, unless they administer the server.
    /// </summary>
    public async Task<GrantInfo> SetGrantAsync(
        Guid universeId, GrantAudienceType audience, Guid? audienceId, UniverseRole role, CancellationToken ct = default)
    {
        var entry = new GrantEntry(audience, audienceId, role);
        if (!entry.IsValid)
        {
            throw new DataException(DataErrorCode.Invalid, "That isn't a valid grant: a role of Viewer, Editor or Manager (or None for one user) for a user, a group, or everyone.");
        }

        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await RequireCapabilitiesAsync(universeId, audience, ct).ConfigureAwait(false);

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAudienceIfAnyAsync(db, audience, audienceId, ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        var universe = await FindUniverseAsync(db, universeId, ct).ConfigureAwait(false);
        await CheckAudienceAsync(db, universe, audience, audienceId, ct).ConfigureAwait(false);

        var existing = await db.Set<UniverseGrant>().Current()
            .SingleOrDefaultAsync(g => g.UniverseId == universeId && g.AudienceType == audience && g.AudienceId == audienceId, ct).ConfigureAwait(false);
        if (existing is not null && existing.Role == role)
        {
            var names = await AudienceNamesAsync(db, [(audience, audienceId)], ct).ConfigureAwait(false);
            return ToInfo(existing, names);
        }

        var now = WriteTime(existing is null ? [] : [existing.ValidFrom]);
        if (existing is not null)
        {
            await CloseAsync(db.Set<UniverseGrant>(), existing.Id, now, ct).ConfigureAwait(false);
            db.Entry(existing).State = EntityState.Detached;
        }

        var grant = new UniverseGrant
        {
            Id = NewId(),
            UniverseId = universeId,
            AudienceType = audience,
            AudienceId = audienceId,
            Role = role,
            ValidFrom = now,
            EditedBy = UserId,
        };
        db.Set<UniverseGrant>().Add(grant);
        await SaveAsync(db, ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeUniversesAsync(db, [universeId], ct).ConfigureAwait(false);

        // An administrator whose own access this raised, however it came about (their own grant, a group they are in, Everyone),
        // is making the audited self-grant (W-03.6): the universe must allow it, and the grant is flagged for the audit.
        if (RaisesMyAccess(changes))
        {
            await RequireSelfGrantAllowedAsync(universeId, ct).ConfigureAwait(false);
            await db.Set<UniverseGrant>().Where(g => g.Id == grant.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.IsAdminSelfGrant, true), ct).ConfigureAwait(false);
            grant.IsAdminSelfGrant = true;
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);

        var audienceNames = await AudienceNamesAsync(db, [(audience, audienceId)], ct).ConfigureAwait(false);
        return ToInfo(grant, audienceNames);
    }

    /// <summary>
    /// Everyone with an account, by display name, for the pickers on the Sharing page (a household server: names are not secret from
    /// each other, A.11). Needs a signed-in user.
    /// </summary>
    public async Task<IReadOnlyList<PersonInfo>> ListPeopleAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var people = await db.Users.AsNoTracking().Where(u => u.Id != GuestAccount.UserId).Select(u => new PersonInfo(u.Id, u.DisplayName)).ToListAsync(ct).ConfigureAwait(false);
        return [.. people.OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Id)];
    }

    /// <summary>Removes a grant, so the audience falls back to whatever else applies (W-03.4). Needs Manager or a server administrator.</summary>
    public async Task RemoveGrantAsync(Guid universeId, Guid grantId, CancellationToken ct = default)
    {
        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        // The audience is only known from the grant, and its lock comes before the universe's: look, lock, then read again under both.
        var audience = await db.Set<UniverseGrant>().AsNoTracking().Current().Where(g => g.Id == grantId && g.UniverseId == universeId)
            .Select(g => new { g.AudienceType, g.AudienceId }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (audience is not null)
        {
            await LockAudienceIfAnyAsync(db, audience.AudienceType, audience.AudienceId, ct).ConfigureAwait(false);
        }

        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        var grant = await db.Set<UniverseGrant>().AsNoTracking().Current()
            .SingleOrDefaultAsync(g => g.Id == grantId && g.UniverseId == universeId, ct).ConfigureAwait(false)
            ?? throw NotFound("grant", grantId);

        await CloseAsync(db.Set<UniverseGrant>(), grant.Id, WriteTime(grant.ValidFrom), ct).ConfigureAwait(false);
        var changes = await Deps.AccessIndex.RecomputeUniversesAsync(db, [universeId], ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
    }

    /// <summary>
    /// Hands a universe to another user (W-03.1). Only the owner or a server administrator can. The previous owner keeps
    /// Manager access unless <paramref name="keepManagerAccess"/> is false. Any grant the new owner had is closed: they own it now.
    /// </summary>
    public async Task TransferOwnershipAsync(Guid universeId, Guid newOwnerUserId, bool keepManagerAccess = true, CancellationToken ct = default)
    {
        if (!IsAdmin)
        {
            await EnsureAsync(universeId, UniverseRole.Owner, ct).ConfigureAwait(false);
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        var universe = await FindUniverseAsync(db, universeId, ct).ConfigureAwait(false);
        await EnsureUserExistsAsync(db, newOwnerUserId, ct).ConfigureAwait(false);
        if (universe.OwnerUserId == newOwnerUserId)
        {
            return;
        }

        var previousOwner = universe.OwnerUserId;
        var userGrants = await db.Set<UniverseGrant>().Current()
            .Where(g => g.UniverseId == universeId && g.AudienceType == GrantAudienceType.User && (g.AudienceId == newOwnerUserId || g.AudienceId == previousOwner))
            .ToListAsync(ct).ConfigureAwait(false);
        // An administrator approved agents for the owner who asked (W-14.3), not for the next one: the new owner asks again.
        var agentAccess = await db.Set<UniverseAgentAccess>().AsNoTracking().Current()
            .SingleOrDefaultAsync(a => a.UniverseId == universeId && a.State != AgentAccessState.Off, ct).ConfigureAwait(false);
        var now = WriteTime(userGrants.Select(g => g.ValidFrom).Concat(agentAccess is null ? [] : [agentAccess.ValidFrom]));
        foreach (var grant in userGrants)
        {
            await CloseAsync(db.Set<UniverseGrant>(), grant.Id, now, ct).ConfigureAwait(false);
            db.Entry(grant).State = EntityState.Detached;
        }

        // Written while the person transferring still holds the universe, which the policies check (A.11).
        if (agentAccess is not null)
        {
            await CloseAsync(db.Set<UniverseAgentAccess>(), agentAccess.Id, now, ct).ConfigureAwait(false);
            db.Set<UniverseAgentAccess>().Add(new UniverseAgentAccess
            {
                Id = NewId(), UniverseId = universeId, State = AgentAccessState.Off, ValidFrom = now, EditedBy = UserId,
            });
            await SaveAsync(db, ct).ConfigureAwait(false);
        }

        await db.Universes.Where(u => u.Id == universeId).ExecuteUpdateAsync(s => s.SetProperty(u => u.OwnerUserId, newOwnerUserId), ct).ConfigureAwait(false);
        if (keepManagerAccess)
        {
            db.Set<UniverseGrant>().Add(new UniverseGrant
            {
                Id = NewId(),
                UniverseId = universeId,
                AudienceType = GrantAudienceType.User,
                AudienceId = previousOwner,
                Role = UniverseRole.Manager,
                ValidFrom = now,
                EditedBy = UserId,
            });
            await SaveAsync(db, ct).ConfigureAwait(false);
        }

        var changes = await Deps.AccessIndex.RecomputeUniversesAsync(db, [universeId], ct).ConfigureAwait(false);

        // Universes isn't versioned, so the change of owner gets its own append-only record. An administrator who made their own
        // access higher this way (usually by becoming the owner) is making the audited self-grant (W-03.6).
        var selfGrant = RaisesMyAccess(changes);
        if (selfGrant)
        {
            await RequireSelfGrantAllowedAsync(universeId, ct).ConfigureAwait(false);
        }

        db.Set<UniverseOwnerChange>().Add(new UniverseOwnerChange
        {
            Id = NewId(),
            UniverseId = universeId,
            PreviousOwnerId = previousOwner,
            NewOwnerId = newOwnerUserId,
            ChangedBy = UserId,
            ChangedAt = now,
            IsAdminSelfGrant = selfGrant,
        });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        Deps.AccessEvents.Raise(changes);
    }

    /// <summary>Every change of owner of the universe, newest first (W-03.6). Managers, the owner and administrators only.</summary>
    public async Task<IReadOnlyList<OwnerChangeEntry>> GetOwnerHistoryAsync(Guid universeId, CancellationToken ct = default)
    {
        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.Set<UniverseOwnerChange>().AsNoTracking().Where(c => c.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var names = await AudienceNamesAsync(
            db, rows.SelectMany(c => new[] { c.PreviousOwnerId, c.NewOwnerId, c.ChangedBy }).Distinct().Select(id => (GrantAudienceType.User, (Guid?)id)), ct).ConfigureAwait(false);
        return [.. rows.OrderByDescending(c => c.ChangedAt).ThenBy(c => c.Id).Select(c => new OwnerChangeEntry(
            c.Id, names[(GrantAudienceType.User, c.PreviousOwnerId)], names[(GrantAudienceType.User, c.NewOwnerId)], c.ChangedBy,
            names[(GrantAudienceType.User, c.ChangedBy)], c.ChangedAt, c.IsAdminSelfGrant))];
    }

    /// <summary>
    /// Sets the label server administrators see for the universe instead of its name (Q-12). Owner only: it is the owner who
    /// agrees to show it. Blank removes it, so administrators see only the ID.
    /// </summary>
    public async Task SetAdminLabelAsync(Guid universeId, string? label, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Owner, ct).ConfigureAwait(false);
        var value = string.IsNullOrWhiteSpace(label) ? null : label.Trim();
        DataException.EnsureStorable(value);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var changed = await db.Universes.Where(u => u.Id == universeId).ExecuteUpdateAsync(s => s.SetProperty(u => u.AdminLabel, value), ct).ConfigureAwait(false);
        if (changed == 0)
        {
            throw NotFound("universe", universeId);
        }
    }

    /// <summary>
    /// "Why can Alice see this?" (W-03.7): the user's effective role and what produced it, from the grants and memberships as
    /// they are now. Managers, the owner and administrators only.
    /// </summary>
    public async Task<AccessExplanation> ExplainAsync(Guid universeId, Guid userId, CancellationToken ct = default)
    {
        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var universe = await FindUniverseAsync(db, universeId, ct).ConfigureAwait(false);
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct).ConfigureAwait(false) ?? throw NotFound("user", userId);
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Current().Where(g => g.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);

        // Through a function: a Manager can't read other people's memberships under the policies (A.11).
        var groups = await db.Database.SqlQuery<GroupRow>($"SELECT out_group AS \"Id\", out_name AS \"Name\" FROM reunion_explain_groups({universeId}, {userId})")
            .ToListAsync(ct).ConfigureAwait(false);

        var entries = grants.Select(g => new GrantEntry(g.AudienceType, g.AudienceId, g.Role)).ToList();
        var effective = AccessRules.Effective(universe.OwnerUserId, userId, entries, groups.Select(g => g.Id).ToHashSet());

        var lines = new List<string>();
        var name = user.DisplayName;
        if (userId == universe.OwnerUserId)
        {
            lines.Add($"{name} owns this universe, so they are always its Owner.");
        }
        else
        {
            var own = grants.SingleOrDefault(g => g.AudienceType == GrantAudienceType.User && g.AudienceId == userId);
            var viaGroups = grants.Where(g => g.AudienceType == GrantAudienceType.Group && groups.Any(m => m.Id == g.AudienceId))
                .Select(g => $"{groups.Single(m => m.Id == g.AudienceId).Name} ({g.Role})").ToList();
            var everyone = grants.SingleOrDefault(g => g.AudienceType == GrantAudienceType.Everyone);
            var global = grants.SingleOrDefault(g => g.AudienceType == GrantAudienceType.Global);

            if (own is not null)
            {
                lines.Add(own.Role == UniverseRole.None
                    ? $"{name} has a grant of their own that blocks access. It overrides anything from groups or Everyone."
                    : $"{name} has a grant of their own: {own.Role}. A grant to one person overrides what groups and Everyone give.");
            }

            if (viaGroups.Count > 0)
            {
                lines.Add($"Through groups: {string.Join(", ", viaGroups)}." + (own is not null ? " Not used, because of their own grant." : string.Empty));
            }

            if (everyone is not null)
            {
                lines.Add($"Shared with everyone on the server: {everyone.Role}." + (own is not null ? " Not used, because of their own grant." : string.Empty));
            }

            if (global is not null)
            {
                lines.Add($"Global: anyone can read it ({global.Role})." + (own is not null ? " Not used, because of their own grant." : string.Empty));
            }

            lines.Add(effective.Source == AccessSource.NoAccess
                ? $"{name} has no access."
                : $"So {name} is {effective.Role}, from {Describe(effective.Source)}.");
        }

        return new AccessExplanation(userId, name, effective.Role, effective.Source, lines);
    }

    /// <summary>Every grant of the universe, current and past, newest first: the access audit log (W-03.6). Managers, the owner and administrators only.</summary>
    public async Task<IReadOnlyList<GrantHistoryEntry>> GetHistoryAsync(Guid universeId, CancellationToken ct = default)
    {
        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Where(g => g.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var names = await AudienceNamesAsync(db, grants.Select(g => (g.AudienceType, g.AudienceId)).Concat(grants.Select(g => (GrantAudienceType.User, (Guid?)g.EditedBy))), ct).ConfigureAwait(false);
        return [.. grants.OrderByDescending(g => g.ValidFrom).ThenBy(g => g.Id).Select(g => new GrantHistoryEntry(
            g.Id, g.AudienceType, g.AudienceId, names[(g.AudienceType, g.AudienceId)], g.Role, g.IsAdminSelfGrant, g.ValidFrom, g.ValidTo,
            g.EditedBy, names[(GrantAudienceType.User, g.EditedBy)]))];
    }

    /// <summary>A group a user belongs to, as the explainer reads it.</summary>
    private sealed class GroupRow
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    private static string Describe(AccessSource source) => source switch
    {
        AccessSource.Owner => "owning it",
        AccessSource.UserGrant => "their own grant",
        AccessSource.GroupGrant => "the highest of their groups' grants",
        AccessSource.EveryoneGrant => "the grant to everyone",
        AccessSource.GlobalGrant => "the global grant",
        _ => "no rule",
    };

    private async Task RequireSelfGrantAllowedAsync(Guid universeId, CancellationToken ct)
    {
        var allowed = await capabilities.CheckAsync(universeId, UniverseCapability.AdminSelfGrant, ct).ConfigureAwait(false);
        if (!allowed.IsAllowed)
        {
            throw new DataException(DataErrorCode.Invalid, allowed.Reason ?? "This universe doesn't allow administrators to grant themselves access.");
        }
    }

    /// <summary>Takes the group's lock, or everyone's, when the grant is to one; a user grant has none.</summary>
    private static Task LockAudienceIfAnyAsync(ReunionDbContext db, GrantAudienceType audience, Guid? audienceId, CancellationToken ct) =>
        audience switch
        {
            GrantAudienceType.Group => LockAudienceAsync(db, audienceId, ct),
            GrantAudienceType.Everyone or GrantAudienceType.Global => LockAudienceAsync(db, null, ct),
            _ => Task.CompletedTask,
        };

    private async Task RequireCapabilitiesAsync(Guid universeId, GrantAudienceType audience, CancellationToken ct)
    {
        var capability = audience switch
        {
            GrantAudienceType.Group => UniverseCapability.GroupGrants,
            GrantAudienceType.Everyone => UniverseCapability.EveryoneGrants,
            GrantAudienceType.Global => UniverseCapability.GlobalGrants,
            _ => (UniverseCapability?)null,
        };
        if (capability is { } c)
        {
            var allowed = await capabilities.CheckAsync(universeId, c, ct).ConfigureAwait(false);
            if (!allowed.IsAllowed)
            {
                throw new DataException(DataErrorCode.Invalid, allowed.Reason ?? "This universe can't be shared that way.");
            }
        }
    }

    private async Task CheckAudienceAsync(ReunionDbContext db, Universe universe, GrantAudienceType audience, Guid? audienceId, CancellationToken ct)
    {
        switch (audience)
        {
            case GrantAudienceType.User:
                await EnsureUserExistsAsync(db, audienceId!.Value, ct).ConfigureAwait(false);
                if (audienceId == universe.OwnerUserId)
                {
                    throw new DataException(DataErrorCode.Invalid, "The owner already has full access.");
                }

                break;

            case GrantAudienceType.Group:
                // Sharing is with your own groups; an administrator may use any (W-03.5). Anyone else gets the same answer for a group
                // that doesn't exist and one they aren't in, so the reply doesn't say which group IDs exist.
                if (!IsAdmin && await MyGroupRoleAsync(db, audienceId!.Value, ct).ConfigureAwait(false) is null)
                {
                    throw new UniverseAccessDeniedException("A universe can only be shared with groups you belong to.");
                }

                if (!await db.Set<Group>().AnyAsync(g => g.Id == audienceId, ct).ConfigureAwait(false))
                {
                    throw NotFound("group", audienceId!.Value);
                }

                break;

            case GrantAudienceType.Everyone:
                if (!await ServerSettingsService.GetBoolAsync(db, ServerSettingKeys.AllowEveryoneSharing, ct).ConfigureAwait(false))
                {
                    throw new DataException(DataErrorCode.Invalid, "This server doesn't allow sharing with everyone.");
                }

                break;

            case GrantAudienceType.Global:
                if (!await ServerSettingsService.GetBoolAsync(db, ServerSettingKeys.AllowGlobalSharing, ct).ConfigureAwait(false))
                {
                    throw new DataException(DataErrorCode.Invalid, "This server doesn't allow global (public) universes.");
                }

                break;
        }
    }

    private static GrantInfo ToInfo(UniverseGrant g, Dictionary<(GrantAudienceType, Guid?), string> names) =>
        new(g.Id, g.AudienceType, g.AudienceId, names[(g.AudienceType, g.AudienceId)], g.Role, g.IsAdminSelfGrant, g.ValidFrom, g.EditedBy);

    /// <summary>Display names for audiences: user names, group names, and "Everyone".</summary>
    internal static async Task<Dictionary<(GrantAudienceType, Guid?), string>> AudienceNamesAsync(
        ReunionDbContext db, IEnumerable<(GrantAudienceType Type, Guid? Id)> audiences, CancellationToken ct)
    {
        var list = audiences.Distinct().ToList();
        var userIds = list.Where(a => a.Type == GrantAudienceType.User && a.Id is not null).Select(a => a.Id!.Value).ToList();
        var groupIds = list.Where(a => a.Type == GrantAudienceType.Group && a.Id is not null).Select(a => a.Id!.Value).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct).ConfigureAwait(false);
        var groups = await db.Set<Group>().AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct).ConfigureAwait(false);
        var names = new Dictionary<(GrantAudienceType, Guid?), string>();
        foreach (var (type, id) in list)
        {
            names[(type, id)] = type switch
            {
                GrantAudienceType.Everyone => "Everyone",
                GrantAudienceType.Global => "Anyone, signed in or not",
                GrantAudienceType.User => id is { } u && users.TryGetValue(u, out var n) ? n : "(unknown user)",
                _ => id is { } g && groups.TryGetValue(g, out var n) ? n : "(unknown group)",
            };
        }

        return names;
    }
}
