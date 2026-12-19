using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>A personal access token, without its secret (W-14.2).</summary>
public sealed record AgentTokenInfo(
    Guid Id, Guid UserId, string UserName, string Name, UniverseRole RoleCap, DateTime CreatedAt, DateTime ExpiresAt, DateTime? RevokedAt)
{
    /// <summary>Whether the token still works at <paramref name="now"/>.</summary>
    public bool IsLive(DateTime now) => RevokedAt is null && ExpiresAt > now;
}

/// <summary>A new token: <see cref="Token"/> is shown once and never stored.</summary>
public sealed record NewAgentToken(string Token, AgentTokenInfo Info);

/// <summary>A token a request presented, once checked: who the agent acts as, and its cap.</summary>
public sealed record AgentSignIn(Guid TokenId, Guid UserId, string TokenName, UniverseRole RoleCap);

/// <summary>A universe's agent access now (W-14.3).</summary>
public sealed record UniverseAgentState(Guid UniverseId, AgentAccessState State, DateTime? Since, Guid? ChangedBy);

/// <summary>A universe whose agent access isn't off, for the administrators' list.</summary>
/// <remarks>Administrators don't read content, so the universe is named by the label its owner chose (Q-12), as in the other admin tools.</remarks>
public sealed record AgentAccessEntry(Guid UniverseId, string? AdminLabel, Guid OwnerUserId, string OwnerName, AgentAccessState State, DateTime Since, Guid ChangedBy, string ChangedByName);

/// <summary>One change of a universe's agent access, for its history.</summary>
public sealed record AgentAccessChange(AgentAccessState State, DateTime At, Guid By, string ByName);

/// <summary>How much an agent token changed in a universe (W-14.6, the audit view).</summary>
public sealed record AgentActivity(Guid TokenId, string TokenName, Guid UserId, int NodeRevisions, int DocumentRevisions, DateTime LastAt, int LinkChanges = 0, int LabelChanges = 0);

/// <summary>
/// Agent access (W-14): personal access tokens, each universe's request / approval, and what agents did. Server only (the tables are in the
/// PostgreSQL model). An agent itself can't use any of it: tokens and approvals are a person's business.
/// </summary>
public sealed class AgentService(DataServiceDependencies deps) : AccessServiceBase(deps)
{
    /// <summary>The longest a token may live.</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromDays(366);

    /// <summary>The longest a token name may be.</summary>
    public const int MaxNameLength = 100;

    // ---- Tokens (W-14.2) ----

    /// <summary>Makes a token for the current user. The returned secret is shown once; only its hash is kept.</summary>
    public async Task<NewAgentToken> CreateTokenAsync(string name, UniverseRole roleCap, TimeSpan lifetime, CancellationToken ct = default)
    {
        RequirePerson();
        name = (name ?? "").Trim();
        if (name.Length is 0 or > MaxNameLength)
        {
            throw new DataException(DataErrorCode.Invalid, $"Give the token a name of 1 to {MaxNameLength} characters.");
        }

        if (!AgentRules.IsValidCap(roleCap))
        {
            throw new DataException(DataErrorCode.Invalid, "A token can read (Viewer) or read and write (Editor), never more.");
        }

        if (lifetime <= TimeSpan.Zero || lifetime > MaxLifetime)
        {
            throw new DataException(DataErrorCode.Invalid, "A token lasts from a minute to a year.");
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await EnsureUserExistsAsync(db, UserId, ct).ConfigureAwait(false);
        var (token, hash) = InviteService.NewToken();
        var now = UtcTime.Now(Deps.Clock);
        var row = new AgentToken
        {
            Id = NewId(),
            UserId = UserId,
            Name = name,
            TokenHash = hash,
            RoleCap = roleCap,
            CreatedAt = now,
            ExpiresAt = now + lifetime,
        };
        db.Set<AgentToken>().Add(row);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new NewAgentToken(TokenPrefix + token, await ToInfoAsync(db, row, ct).ConfigureAwait(false));
    }

    /// <summary>The current user's tokens, newest first; administrators can list everyone's with <paramref name="allUsers"/>.</summary>
    public async Task<IReadOnlyList<AgentTokenInfo>> ListTokensAsync(bool allUsers = false, CancellationToken ct = default)
    {
        RequirePerson();
        if (allUsers)
        {
            RequireAdmin();
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var userId = UserId;
        var rows = await db.Set<AgentToken>().AsNoTracking().Where(t => allUsers || t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt).ToListAsync(ct).ConfigureAwait(false);
        var names = await UserNamesAsync(db, rows.Select(r => r.UserId), ct).ConfigureAwait(false);
        return [.. rows.Select(r => ToInfo(r, names))];
    }

    /// <summary>Revokes a token: its owner or an administrator. The agent's next call fails. Revoking twice does nothing.</summary>
    public async Task RevokeTokenAsync(Guid tokenId, CancellationToken ct = default)
    {
        RequirePerson();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var row = await db.Set<AgentToken>().AsNoTracking().SingleOrDefaultAsync(t => t.Id == tokenId, ct).ConfigureAwait(false)
            ?? throw NotFound("token", tokenId);
        if (row.UserId != UserId)
        {
            RequireAdmin();
        }

        var now = UtcTime.Now(Deps.Clock);
        var userId = UserId;
        await db.Set<AgentToken>().Where(t => t.Id == tokenId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedBy, userId), ct).ConfigureAwait(false);
    }

    /// <summary>What every token starts with, so a leaked one is easy to recognise (and to search logs and code for).</summary>
    public const string TokenPrefix = "rla_";

    /// <summary>
    /// Checks a token a request presented (W-14.2): live, its user's account not removed, and not the guest. Null if not. Runs before
    /// anyone is known, so it reads as the system, like redeeming an invite; it only ever looks the hash up.
    /// </summary>
    public async Task<AgentSignIn?> SignInAsync(string? presented, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(presented) || !presented.StartsWith(TokenPrefix, StringComparison.Ordinal) || presented.Length > 200)
        {
            return null;
        }

        var hash = InviteService.Hash(presented[TokenPrefix.Length..]);
        var now = UtcTime.Now(Deps.Clock);
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        var row = await db.Set<AgentToken>().AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAt == null && t.ExpiresAt > now, ct).ConfigureAwait(false);
        if (row is null || row.UserId == GuestAccount.UserId
            || !await db.Users.AnyAsync(u => u.Id == row.UserId && EF.Property<DateTime?>(u, AccessModel.RetiredAt) == null, ct).ConfigureAwait(false))
        {
            return null;
        }

        return new AgentSignIn(row.Id, row.UserId, row.Name, row.RoleCap);
    }

    // ---- A universe's agent access (W-14.3) ----

    /// <summary>A universe's agent access: anyone who can read it, and administrators.</summary>
    public async Task<UniverseAgentState> GetStateAsync(Guid universeId, CancellationToken ct = default)
    {
        if (!IsAdmin)
        {
            await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var row = await CurrentStateAsync(db, universeId, ct).ConfigureAwait(false);
        return new UniverseAgentState(universeId, row?.State ?? AgentAccessState.Off, row?.ValidFrom, row?.EditedBy);
    }

    /// <summary>Whether the server allows agents at all (the administrators' switch).</summary>
    public async Task<bool> ServerAllowsAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await ServerSettingsService.GetBoolAsync(db, ServerSettingKeys.AllowAgentAccess, ct).ConfigureAwait(false);
    }

    /// <summary>An Owner or Manager asks for agent access; an administrator decides. Only while the server allows agents.</summary>
    public Task RequestAsync(Guid universeId, CancellationToken ct = default) =>
        ChangeStateAsync(universeId, AgentAccessState.Requested, ct);

    /// <summary>An administrator approves a request.</summary>
    public Task ApproveAsync(Guid universeId, CancellationToken ct = default) =>
        ChangeStateAsync(universeId, AgentAccessState.Approved, ct);

    /// <summary>An administrator turns a request down.</summary>
    public Task DenyAsync(Guid universeId, CancellationToken ct = default) =>
        ChangeStateAsync(universeId, AgentAccessState.Denied, ct);

    /// <summary>Turns agent access off (or withdraws a request): the universe's Owner or Managers, or an administrator, without approval.</summary>
    public Task TurnOffAsync(Guid universeId, CancellationToken ct = default) =>
        ChangeStateAsync(universeId, AgentAccessState.Off, ct);

    private async Task ChangeStateAsync(Guid universeId, AgentAccessState next, CancellationToken ct)
    {
        RequirePerson();
        var byAdmin = next is AgentAccessState.Approved or AgentAccessState.Denied;
        if (byAdmin)
        {
            RequireAdmin();
        }
        else if (next == AgentAccessState.Requested)
        {
            await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        }
        else
        {
            await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        _ = await FindUniverseAsync(db, universeId, ct).ConfigureAwait(false);
        var current = await CurrentStateAsync(db, universeId, ct).ConfigureAwait(false);
        var state = current?.State ?? AgentAccessState.Off;
        if (state == next)
        {
            return;
        }

        switch (next)
        {
            case AgentAccessState.Requested when !await ServerSettingsService.GetBoolAsync(db, ServerSettingKeys.AllowAgentAccess, ct).ConfigureAwait(false):
                throw new DataException(DataErrorCode.Invalid, "The server doesn't allow agents. An administrator can turn them on in the server settings.");
            case AgentAccessState.Requested when state == AgentAccessState.Approved:
                throw new DataException(DataErrorCode.Invalid, "Agents are already allowed here.");
            case AgentAccessState.Approved or AgentAccessState.Denied when state != AgentAccessState.Requested:
                throw new DataException(DataErrorCode.Conflict, "Nobody is asking for agent access to this universe now. Reload and look again.");
        }

        var now = WriteTime(current is null ? [] : [current.ValidFrom]);
        if (current is not null)
        {
            await CloseAsync(db.Set<UniverseAgentAccess>(), current.Id, now, ct).ConfigureAwait(false);
        }

        db.Set<UniverseAgentAccess>().Add(new UniverseAgentAccess { Id = NewId(), UniverseId = universeId, State = next, ValidFrom = now, EditedBy = UserId });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Every universe whose agent access isn't off, requests first (administrators).</summary>
    public async Task<IReadOnlyList<AgentAccessEntry>> ListAccessAsync(CancellationToken ct = default)
    {
        RequirePerson();
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await (
                from a in db.Set<UniverseAgentAccess>().AsNoTracking().Current()
                join u in db.Universes.AsNoTracking() on a.UniverseId equals u.Id
                where a.State != AgentAccessState.Off
                select new { a.UniverseId, u.AdminLabel, u.OwnerUserId, a.State, a.ValidFrom, a.EditedBy })
            .ToListAsync(ct).ConfigureAwait(false);
        var names = await UserNamesAsync(db, rows.SelectMany(r => new[] { r.OwnerUserId, r.EditedBy }), ct).ConfigureAwait(false);
        return [.. rows
            .OrderBy(r => r.State == AgentAccessState.Requested ? 0 : 1).ThenByDescending(r => r.ValidFrom)
            .Select(r => new AgentAccessEntry(r.UniverseId, r.AdminLabel, r.OwnerUserId, names.GetValueOrDefault(r.OwnerUserId, ""), r.State, r.ValidFrom, r.EditedBy, names.GetValueOrDefault(r.EditedBy, "")))];
    }

    /// <summary>The history of a universe's agent access, newest first (its Managers and administrators).</summary>
    public async Task<IReadOnlyList<AgentAccessChange>> GetHistoryAsync(Guid universeId, CancellationToken ct = default)
    {
        await RequireManagerOrAdminAsync(universeId, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.Set<UniverseAgentAccess>().AsNoTracking().Where(a => a.UniverseId == universeId)
            .OrderByDescending(a => a.ValidFrom).ToListAsync(ct).ConfigureAwait(false);
        var names = await UserNamesAsync(db, rows.Select(r => r.EditedBy), ct).ConfigureAwait(false);
        return [.. rows.Select(r => new AgentAccessChange(r.State, r.ValidFrom, r.EditedBy, names.GetValueOrDefault(r.EditedBy, "")))];
    }

    /// <summary>
    /// What agents changed in a universe, per token (W-14.6): revision counts and the last change, never content. Its Managers see it;
    /// an administrator needs access to the universe like for any content.
    /// </summary>
    public async Task<IReadOnlyList<AgentActivity>> GetActivityAsync(Guid universeId, CancellationToken ct = default)
    {
        RequirePerson();
        await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var nodes = await db.NodeRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && r.AgentTokenId != null)
            .GroupBy(r => r.AgentTokenId!.Value).Select(g => new { g.Key, Count = g.Count(), Last = g.Max(r => r.ValidFrom) })
            .ToListAsync(ct).ConfigureAwait(false);
        var documents = await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && r.AgentTokenId != null)
            .GroupBy(r => r.AgentTokenId!.Value).Select(g => new { g.Key, Count = g.Count(), Last = g.Max(r => r.ValidFrom) })
            .ToListAsync(ct).ConfigureAwait(false);
        // A link or label counts once for being made and once for being ended: each is one thing the agent did (W-14.6).
        var rows = new List<(Guid Token, DateTime At)>();
        rows.AddRange(await ChangesAsync(db.NodeReferences, universeId, ct).ConfigureAwait(false));
        var linkCount = rows.GroupBy(r => r.Token).ToDictionary(g => g.Key, g => g.Count());
        var labels = await ChangesAsync(db.DocumentVersionTags, universeId, ct).ConfigureAwait(false);
        var labelCount = labels.GroupBy(r => r.Token).ToDictionary(g => g.Key, g => g.Count());
        rows.AddRange(labels);
        var lastRow = rows.GroupBy(r => r.Token).ToDictionary(g => g.Key, g => g.Max(r => r.At));
        var tokenIds = nodes.Select(n => n.Key).Concat(documents.Select(d => d.Key)).Concat(lastRow.Keys).Distinct().ToList();
        var tokens = await TokenNamesAsync(db, tokenIds, ct).ConfigureAwait(false);
        return [.. tokenIds.Select(id =>
            {
                var n = nodes.SingleOrDefault(x => x.Key == id);
                var d = documents.SingleOrDefault(x => x.Key == id);
                var (name, user) = tokens.GetValueOrDefault(id, ("(unknown token)", Guid.Empty));
                var last = new[] { n?.Last, d?.Last, lastRow.TryGetValue(id, out var row) ? row : null }.Max() ?? DateTime.MinValue;
                return new AgentActivity(id, name, user, n?.Count ?? 0, d?.Count ?? 0, last, linkCount.GetValueOrDefault(id), labelCount.GetValueOrDefault(id));
            }).OrderByDescending(a => a.LastAt)];
    }

    /// <summary>The token and time of each link or label row an agent started or ended in the universe.</summary>
    private static async Task<List<(Guid Token, DateTime At)>> ChangesAsync<T>(IQueryable<T> rows, Guid universeId, CancellationToken ct)
        where T : class, IAgentLifetime
    {
        var changed = await rows.AsNoTracking()
            .Where(r => EF.Property<Guid>(r, "UniverseId") == universeId && (r.AgentTokenId != null || r.EndedByAgentTokenId != null))
            .Select(r => new { r.AgentTokenId, r.ValidFrom, r.EndedByAgentTokenId, r.ValidTo })
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. changed.Where(r => r.AgentTokenId != null).Select(r => (r.AgentTokenId!.Value, r.ValidFrom)),
            .. changed.Where(r => r.EndedByAgentTokenId != null && r.ValidTo != null).Select(r => (r.EndedByAgentTokenId!.Value, r.ValidTo!.Value))];
    }

    /// <summary>
    /// The names of agent tokens, for a universe's history ("via agent: name"). Anyone who can read the universe gets the names of the
    /// tokens its revisions name (shown with them, like a user's name), and everyone their own tokens' names; other IDs are left out.
    /// Reads past the tokens' policy as the system, names only, once the revisions have been checked as the caller.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, string>> GetTokenNamesAsync(Guid universeId, IEnumerable<Guid> tokenIds, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var ids = tokenIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var seen = new HashSet<Guid>();
        await using (var db = await OpenAsync(ct).ConfigureAwait(false))
        {
            var userId = UserId;
            foreach (var chunk in ids.Chunk(IdChunks.Size))
            {
                seen.UnionWith(await db.NodeRevisions.AsNoTracking()
                    .Where(r => r.UniverseId == universeId && r.AgentTokenId != null && chunk.Contains(r.AgentTokenId.Value))
                    .Select(r => r.AgentTokenId!.Value).Distinct().ToListAsync(ct).ConfigureAwait(false));
                seen.UnionWith(await db.DocumentRevisions.AsNoTracking()
                    .Where(r => r.UniverseId == universeId && r.AgentTokenId != null && chunk.Contains(r.AgentTokenId.Value))
                    .Select(r => r.AgentTokenId!.Value).Distinct().ToListAsync(ct).ConfigureAwait(false));
                foreach (var lifetimes in new IQueryable<IAgentLifetime>[] { db.NodeReferences, db.DocumentVersionTags })
                {
                    var rows = await lifetimes.AsNoTracking()
                        .Where(r => EF.Property<Guid>(r, "UniverseId") == universeId && r.AgentTokenId != null && chunk.Contains(r.AgentTokenId.Value))
                        .Select(r => r.AgentTokenId!.Value).Distinct().ToListAsync(ct).ConfigureAwait(false);
                    seen.UnionWith(rows);
                }

                seen.UnionWith(await db.Set<AgentToken>().AsNoTracking().Where(t => t.UserId == userId && chunk.Contains(t.Id))
                    .Select(t => t.Id).ToListAsync(ct).ConfigureAwait(false));
            }
        }

        if (seen.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        await using var system = await OpenSystemAsync(ct).ConfigureAwait(false);
        var names = await TokenNamesAsync(system, seen, ct).ConfigureAwait(false);
        return names.ToDictionary(n => n.Key, n => n.Value.Name);
    }

    private static async Task<Dictionary<Guid, (string Name, Guid UserId)>> TokenNamesAsync(ReunionDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var result = new Dictionary<Guid, (string, Guid)>();
        foreach (var chunk in ids.Chunk(IdChunks.Size))
        {
            foreach (var t in await db.Set<AgentToken>().AsNoTracking().Where(t => chunk.Contains(t.Id))
                         .Select(t => new { t.Id, t.Name, t.UserId }).ToListAsync(ct).ConfigureAwait(false))
            {
                result[t.Id] = (t.Name, t.UserId);
            }
        }

        return result;
    }

    // ---- Helpers ----

    /// <summary>Tokens and approvals are a person's business: an agent can't make, list or approve them.</summary>
    private void RequirePerson()
    {
        if (IsAgent)
        {
            throw new UniverseAccessDeniedException("An agent can't do this.");
        }

        if (Deps.User.IsGuest)
        {
            throw new UniverseAccessDeniedException("Sign in to do this.");
        }
    }

    private static Task<UniverseAgentAccess?> CurrentStateAsync(ReunionDbContext db, Guid universeId, CancellationToken ct) =>
        db.Set<UniverseAgentAccess>().AsNoTracking().Current().SingleOrDefaultAsync(a => a.UniverseId == universeId, ct);

    private static async Task<Dictionary<Guid, string>> UserNamesAsync(ReunionDbContext db, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        var result = new Dictionary<Guid, string>();
        foreach (var chunk in ids.Chunk(IdChunks.Size))
        {
            foreach (var u in await db.Users.AsNoTracking().Where(u => chunk.Contains(u.Id)).Select(u => new { u.Id, u.DisplayName })
                         .ToListAsync(ct).ConfigureAwait(false))
            {
                result[u.Id] = u.DisplayName;
            }
        }

        return result;
    }

    private static async Task<AgentTokenInfo> ToInfoAsync(ReunionDbContext db, AgentToken row, CancellationToken ct) =>
        ToInfo(row, await UserNamesAsync(db, [row.UserId], ct).ConfigureAwait(false));

    private static AgentTokenInfo ToInfo(AgentToken r, IReadOnlyDictionary<Guid, string> names) =>
        new(r.Id, r.UserId, names.GetValueOrDefault(r.UserId, ""), r.Name, r.RoleCap, r.CreatedAt, r.ExpiresAt, r.RevokedAt);
}
