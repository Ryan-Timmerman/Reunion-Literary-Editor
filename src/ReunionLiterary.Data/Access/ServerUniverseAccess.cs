using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Access;

/// <summary>
/// The server's access check (W-03.10): reads the user's row in <c>UniverseAccess</c> every time, so a revoked grant stops
/// working at once (W-03.8). A server administrator has no special access to a universe's content: they must grant
/// themselves a role first, which is recorded (W-03.6).
/// An agent (W-14) gets its user's role capped by <see cref="AgentRules"/>, and only while its token is live, the server allows agents
/// and the universe is approved; all three are read on every check, so turning any of them off stops the agent's next call.
/// </summary>
public sealed class ServerUniverseAccess(IDbContextFactory<ReunionDbContext> dbFactory, ICurrentUser user, TimeProvider clock) : IUniverseAccess
{
    public async ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default)
    {
        var role = await GetRoleAsync(universeId, cancellationToken).ConfigureAwait(false);
        if (role < required || role == UniverseRole.None)
        {
            throw new UniverseAccessDeniedException(universeId, required);
        }
    }

    public async ValueTask<UniverseRole> GetRoleAsync(Guid universeId, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var userId = user.UserId;
        var role = await db.Set<UniverseAccessRow>().AsNoTracking()
            .Where(r => r.UniverseId == universeId && r.UserId == userId)
            .Select(r => (UniverseRole?)r.Role).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? UniverseRole.None;
        if (user.AgentTokenId is not { } tokenId)
        {
            return role;
        }

        var agent = await AgentContextAsync(db, tokenId, cancellationToken).ConfigureAwait(false);
        if (agent is not { } a)
        {
            return UniverseRole.None;
        }

        var state = await db.Set<UniverseAgentAccess>().AsNoTracking().Current().Where(x => x.UniverseId == universeId)
            .Select(x => (AgentAccessState?)x.State).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? AgentAccessState.Off;
        return AgentRules.Effective(role, a.Cap, a.ServerAllows, state);
    }

    public async ValueTask<UniverseAccessScope?> GetScopeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var userId = user.UserId;
        var roles = await db.Set<UniverseAccessRow>().AsNoTracking()
            .Where(r => r.UserId == userId)
            .ToDictionaryAsync(r => r.UniverseId, r => r.Role, cancellationToken).ConfigureAwait(false);
        if (user.AgentTokenId is not { } tokenId)
        {
            return UniverseAccessScope.Of(roles);
        }

        var agent = await AgentContextAsync(db, tokenId, cancellationToken).ConfigureAwait(false);
        if (agent is not { } a)
        {
            return UniverseAccessScope.Of(new Dictionary<Guid, UniverseRole>());
        }

        var approved = (await db.Set<UniverseAgentAccess>().AsNoTracking().Current().Where(x => x.State == AgentAccessState.Approved)
            .Select(x => x.UniverseId).ToListAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
        var capped = new Dictionary<Guid, UniverseRole>();
        foreach (var (universeId, role) in roles)
        {
            var agentRole = AgentRules.Effective(role, a.Cap, a.ServerAllows, approved.Contains(universeId) ? AgentAccessState.Approved : AgentAccessState.Off);
            if (agentRole >= UniverseRole.Viewer)
            {
                capped[universeId] = agentRole;
            }
        }

        return UniverseAccessScope.Of(capped);
    }

    /// <summary>
    /// The agent's token cap and the server switch, or null when the token is no longer live: revoked, expired, or not this user's
    /// (W-14.2). Read every time, so revoking a token stops the agent's next call.
    /// </summary>
    private async Task<(UniverseRole Cap, bool ServerAllows)?> AgentContextAsync(ReunionDbContext db, Guid tokenId, CancellationToken ct)
    {
        if (user.UserId == GuestAccount.UserId)
        {
            return null;
        }

        var now = UtcTime.Now(clock);
        var userId = user.UserId;
        var cap = await db.Set<AgentToken>().AsNoTracking()
            .Where(t => t.Id == tokenId && t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .Select(t => (UniverseRole?)t.RoleCap).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (cap is not { } c)
        {
            return null;
        }

        return (c, await Services.ServerSettingsService.GetBoolAsync(db, Services.ServerSettingKeys.AllowAgentAccess, ct).ConfigureAwait(false));
    }

    private async Task<ReunionDbContext> OpenAsync(CancellationToken ct)
    {
        var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.SetSessionUser(user.UserId, user.IsServerAdmin && user.AgentTokenId is null);
        return db;
    }
}
