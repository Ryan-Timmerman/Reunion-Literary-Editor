using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>A saved structure design (W-14.12). <see cref="AgentName"/> is the name of the agent token that saved it last.</summary>
public sealed record StructureDesignInfo(
    Guid Id, string Name, string Description, int Version, DateTime CreatedAt, DateTime UpdatedAt, DateTime? UsedAt, Guid? UniverseId,
    Guid? AgentTokenId, string? AgentName);

/// <summary>What a share code gives: the parts of someone's design that a copy is made of.</summary>
public sealed class SharedDesign
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>A <c>UniverseStructure</c> as JSON.</summary>
    public string Definition { get; set; } = "";
}

/// <summary>A new share code. <see cref="Code"/> is shown once: only its hash is stored.</summary>
public sealed record DesignShareCode(string Code, DateTime ExpiresAt);

/// <summary>A design with its structure.</summary>
public sealed record StructureDesignDetail(StructureDesignInfo Info, UniverseStructure Structure);

/// <summary>What saving a design did. <see cref="Design"/> is null if the blueprint had errors, and then nothing was stored.</summary>
public sealed record DesignSaveResult(StructureDesignDetail? Design, IReadOnlyList<StructureIssue> Issues);

/// <summary>
/// Structure designs (W-14.12): proposals that a user, or their agent, saves and only the user turns into a universe
/// (<see cref="UniverseService.CreateFromDesignAsync"/>). PostgreSQL only. Every operation is limited to the current user's own designs,
/// which row-level security enforces too (A.11). An agent needs a live token and the server's agent switch on every call, and a token
/// capped at Viewer only reads. No universe is involved, so <see cref="IUniverseAccess"/> has nothing to check.
/// </summary>
public sealed class StructureDesignService(DataServiceDependencies deps) : AccessServiceBase(deps)
{
    /// <summary>The most designs a user can have that no universe was created from.</summary>
    public const int MaxUnused = 20;

    /// <summary>What every share code starts with, so one is recognizable and isn't mistaken for a token or an invite.</summary>
    public const string ShareCodePrefix = "rld_";

    /// <summary>How long a share code works.</summary>
    public static readonly TimeSpan ShareCodeLifetime = TimeSpan.FromDays(14);

    // One answer for wrong, expired, withdrawn and ended, so it says nothing about which codes exist.
    private const string CodeRefused = "That code doesn't work. It may be mistyped, expired or withdrawn.";

    /// <summary>
    /// Saves a new design, or with <paramref name="designId"/> replaces one that is unused and still at
    /// <paramref name="expectedVersion"/>. Returns every problem of an invalid blueprint and stores nothing.
    /// </summary>
    public async Task<DesignSaveResult> SaveAsync(
        StructureBlueprint blueprint, Guid? designId = null, int? expectedVersion = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(blueprint);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureAllowedAsync(db, writing: true, ct).ConfigureAwait(false);
        if (designId is not null && expectedVersion is null)
        {
            throw new DataException(DataErrorCode.Invalid, "Replacing a design needs the version you last saw.");
        }

        var built = blueprint.Build();
        if (built.Structure is not { } structure)
        {
            return new DesignSaveResult(null, built.Issues);
        }

        var userId = UserId;
        var agentTokenId = Deps.User.AgentTokenId;
        var name = blueprint.Name!.Trim();
        var description = blueprint.Description?.Trim() ?? "";
        var definition = StructureJson.Serialize(structure);
        var definitionVersion = structure.DefinitionVersion;

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        Guid id;
        if (designId is { } existing)
        {
            id = existing;
            var version = expectedVersion!.Value;
            var current = await FindAsync(db, existing, ct).ConfigureAwait(false);
            var now = WriteTime(current.UpdatedAt);

            // Conditional, so of two saves from the same version only one changes the row (R-04).
            var changed = await db.Set<StructureDesign>()
                .Where(d => d.Id == existing && d.UserId == userId && d.Version == version && d.UsedAt == null)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(d => d.Name, name)
                        .SetProperty(d => d.Description, description)
                        .SetProperty(d => d.Definition, definition)
                        .SetProperty(d => d.DefinitionVersion, definitionVersion)
                        .SetProperty(d => d.AgentTokenId, agentTokenId)
                        .SetProperty(d => d.UpdatedAt, now)
                        // A share code is for the design as it was when shared, so a revision ends it.
                        .SetProperty(d => d.ShareHash, (string?)null)
                        .SetProperty(d => d.ShareExpiresAt, (DateTime?)null)
                        .SetProperty(d => d.Version, version + 1),
                    ct)
                .ConfigureAwait(false);
            if (changed != 1)
            {
                EnsureUnused(await FindAsync(db, existing, ct).ConfigureAwait(false), " Save it as a new design instead.");
                throw Revised();
            }
        }
        else
        {
            await LockAndEnsureRoomAsync(db, ct).ConfigureAwait(false);

            id = NewId();
            var now = UtcTime.Now(Deps.Clock);
            db.Set<StructureDesign>().Add(new StructureDesign
            {
                Id = id,
                UserId = userId,
                AgentTokenId = agentTokenId,
                Name = name,
                Description = description,
                Definition = definition,
                DefinitionVersion = definitionVersion,
                Version = 1,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await SaveAsync(db, ct).ConfigureAwait(false);
        }

        var saved = await ReadAsync(db, id, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new DesignSaveResult(saved, built.Issues);
    }

    /// <summary>The user's designs, used ones included, most recently saved first.</summary>
    public async Task<IReadOnlyList<StructureDesignInfo>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureAllowedAsync(db, writing: false, ct).ConfigureAwait(false);
        var userId = UserId;
        // Not the structures: a list needs none of them, and each can be large.
        var rows = await db.Set<StructureDesign>().Where(d => d.UserId == userId)
            .OrderByDescending(d => d.UpdatedAt).ThenByDescending(d => d.Id)
            .Select(d => new StructureDesignInfo(
                d.Id, d.Name, d.Description, d.Version, d.CreatedAt, d.UpdatedAt, d.UsedAt, d.UniverseId, d.AgentTokenId, null))
            .ToListAsync(ct).ConfigureAwait(false);
        var agents = await db.Set<AgentToken>().AsNoTracking().Where(t => t.UserId == userId)
            .ToDictionaryAsync(t => t.Id, t => t.Name, ct).ConfigureAwait(false);
        return [.. rows.Select(d => d with { AgentName = d.AgentTokenId is { } token ? agents.GetValueOrDefault(token) : null })];
    }

    /// <summary>One of the user's designs, or <see cref="DataErrorCode.NotFound"/> (which is also the answer for someone else's).</summary>
    public async Task<StructureDesignDetail> GetAsync(Guid designId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureAllowedAsync(db, writing: false, ct).ConfigureAwait(false);
        return await ReadAsync(db, designId, ct).ConfigureAwait(false);
    }

    /// <summary>Deletes one of the user's designs. A person only; a universe made from it is unaffected.</summary>
    public async Task DeleteAsync(Guid designId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsureAllowedAsync(db, writing: true, ct).ConfigureAwait(false);
        if (IsAgent)
        {
            throw new UniverseAccessDeniedException("An agent can't delete a design.");
        }

        var userId = UserId;
        if (await db.Set<StructureDesign>().Where(d => d.Id == designId && d.UserId == userId).ExecuteDeleteAsync(ct).ConfigureAwait(false) != 1)
        {
            throw NotFound("design", designId);
        }
    }

    /// <summary>
    /// Makes a share code for an unused design still at <paramref name="expectedVersion"/>, replacing any earlier one. A person only.
    /// The code ends after <see cref="ShareCodeLifetime"/>, when revoked, and when the design is revised, deleted or made into a universe.
    /// </summary>
    public async Task<DesignShareCode> CreateShareCodeAsync(Guid designId, int expectedVersion, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsurePersonAsync(db, ct).ConfigureAwait(false);
        var userId = UserId;
        var (token, _) = InviteService.NewToken();
        var code = ShareCodePrefix + token;
        var hash = InviteService.Hash(code);
        var expires = UtcTime.Now(Deps.Clock) + ShareCodeLifetime;
        var changed = await db.Set<StructureDesign>()
            .Where(d => d.Id == designId && d.UserId == userId && d.Version == expectedVersion && d.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ShareHash, hash).SetProperty(d => d.ShareExpiresAt, expires), ct)
            .ConfigureAwait(false);
        if (changed != 1)
        {
            EnsureUnused(await FindAsync(db, designId, ct).ConfigureAwait(false));
            throw Revised();
        }

        return new DesignShareCode(code, expires);
    }

    /// <summary>When the design's share code stops working, or null if no code works now. A person only.</summary>
    public async Task<DateTime?> GetShareExpiryAsync(Guid designId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsurePersonAsync(db, ct).ConfigureAwait(false);
        var design = await FindAsync(db, designId, ct).ConfigureAwait(false);
        return design.UsedAt is null && design.ShareExpiresAt > UtcTime.Now(Deps.Clock) ? design.ShareExpiresAt : null;
    }

    /// <summary>Withdraws the design's share code, if it has one. Copies already made stay. A person only.</summary>
    public async Task RevokeShareCodeAsync(Guid designId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsurePersonAsync(db, ct).ConfigureAwait(false);
        var userId = UserId;
        var changed = await db.Set<StructureDesign>().Where(d => d.Id == designId && d.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ShareHash, (string?)null).SetProperty(d => d.ShareExpiresAt, (DateTime?)null), ct)
            .ConfigureAwait(false);
        if (changed != 1)
        {
            throw NotFound("design", designId);
        }
    }

    /// <summary>
    /// Copies the design a live share code stands for into the user's own designs: version 1, unused, saved by no agent. The same code
    /// can be redeemed by several people. A person only.
    /// </summary>
    public async Task<StructureDesignDetail> RedeemShareCodeAsync(string code, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(code);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await EnsurePersonAsync(db, ct).ConfigureAwait(false);
        code = code.Trim();
        var now = UtcTime.Now(Deps.Clock);
        if (!code.StartsWith(ShareCodePrefix, StringComparison.Ordinal) || code.Length > 100
            || await db.FindSharedDesignAsync(InviteService.Hash(code), now, ct).ConfigureAwait(false) is not { } shared)
        {
            throw new DataException(DataErrorCode.NotFound, CodeRefused);
        }

        var structure = ReadShared(shared);
        var userId = UserId;
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAndEnsureRoomAsync(db, ct).ConfigureAwait(false);
        var id = NewId();
        db.Set<StructureDesign>().Add(new StructureDesign
        {
            Id = id,
            UserId = userId,
            Name = shared.Name,
            Description = shared.Description,
            Definition = shared.Definition,
            DefinitionVersion = structure.DefinitionVersion,
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await SaveAsync(db, ct).ConfigureAwait(false);
        var saved = await ReadAsync(db, id, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return saved;
    }

    // What another account stored is checked like anything new, with the blueprint's limits as well as the structure's rules.
    private static UniverseStructure ReadShared(SharedDesign shared)
    {
        const string Unusable = "The shared design can't be used: it doesn't pass the checks of this server.";
        UniverseStructure structure;
        try
        {
            structure = StructureJson.Deserialize(shared.Definition);
        }
        catch (JsonException ex)
        {
            throw new DataException(DataErrorCode.InvalidStructure, Unusable, ex);
        }

        if (!structure.Validate().IsValid || !StructureBlueprint.FromStructure(structure, shared.Name, shared.Description).Build().IsValid)
        {
            throw new DataException(DataErrorCode.InvalidStructure, Unusable);
        }

        return structure;
    }

    // Before a new design is added, inside its transaction.
    private async Task LockAndEnsureRoomAsync(ReunionDbContext db, CancellationToken ct)
    {
        var userId = UserId;
        await db.LockDesignsAsync(userId, ct).ConfigureAwait(false);

        // A removed account's open session lasts a little longer, and must leave nothing behind.
        if (await db.Users.AnyAsync(u => u.Id == userId && EF.Property<DateTime?>(u, AccessModel.RetiredAt) != null, ct).ConfigureAwait(false))
        {
            throw new UniverseAccessDeniedException("This account has been removed.");
        }
        if (await db.Set<StructureDesign>().CountAsync(d => d.UserId == userId && d.UsedAt == null, ct).ConfigureAwait(false) >= MaxUnused)
        {
            throw new DataException(DataErrorCode.Invalid,
                $"You already have {MaxUnused} unused designs. Replace one of them, or delete some in the New universe panel.");
        }
    }

    // Sharing is a person's decision: an agent never makes, sees or redeems a code.
    private async Task EnsurePersonAsync(ReunionDbContext db, CancellationToken ct)
    {
        if (IsAgent)
        {
            throw new UniverseAccessDeniedException("An agent can't share designs.");
        }

        await EnsureAllowedAsync(db, writing: true, ct).ConfigureAwait(false);
    }

    internal static void EnsureUnused(StructureDesign design, string hint = "")
    {
        if (design.UsedAt is not null)
        {
            throw new DataException(DataErrorCode.Invalid, "A universe has already been created from this design." + hint);
        }
    }

    internal static DataException Revised() =>
        new(DataErrorCode.Conflict, "This design was changed since it was loaded. Reload it and look again.");

    internal static UniverseStructure ReadDefinition(StructureDesign design)
    {
        try
        {
            return StructureJson.Deserialize(design.Definition);
        }
        catch (JsonException ex)
        {
            throw new DataException(DataErrorCode.InvalidStructure, "This design's stored structure can't be read.", ex);
        }
    }

    // For an agent the token and the server's switch are read on every call, as ServerUniverseAccess does, so turning either off stops
    // the next one. A person's designs stay usable with the switch off.
    private async Task EnsureAllowedAsync(ReunionDbContext db, bool writing, CancellationToken ct)
    {
        if (Deps.User.IsGuest)
        {
            throw new UniverseAccessDeniedException("Sign in to use structure designs.");
        }

        if (Deps.User.AgentTokenId is not { } tokenId)
        {
            return;
        }

        var userId = UserId;
        var now = UtcTime.Now(Deps.Clock);
        var cap = await db.Set<AgentToken>().AsNoTracking()
            .Where(t => t.Id == tokenId && t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .Select(t => (UniverseRole?)t.RoleCap).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        if (cap is not { } role || !await ServerSettingsService.GetBoolAsync(db, ServerSettingKeys.AllowAgentAccess, ct).ConfigureAwait(false))
        {
            throw new UniverseAccessDeniedException("Agent access isn't available on this server, or this token no longer works.");
        }

        if (writing && role < UniverseRole.Editor)
        {
            throw new UniverseAccessDeniedException("This token is read-only, so it can't save designs.");
        }
    }

    private async Task<StructureDesign> FindAsync(ReunionDbContext db, Guid designId, CancellationToken ct)
    {
        var userId = UserId;
        return await db.Set<StructureDesign>().AsNoTracking().SingleOrDefaultAsync(d => d.Id == designId && d.UserId == userId, ct).ConfigureAwait(false)
            ?? throw NotFound("design", designId);
    }

    private async Task<StructureDesignDetail> ReadAsync(ReunionDbContext db, Guid designId, CancellationToken ct)
    {
        var design = await FindAsync(db, designId, ct).ConfigureAwait(false);
        var agent = design.AgentTokenId is { } token
            ? await db.Set<AgentToken>().AsNoTracking().Where(t => t.Id == token).Select(t => t.Name).SingleOrDefaultAsync(ct).ConfigureAwait(false)
            : null;
        return new StructureDesignDetail(Info(design, agent), ReadDefinition(design));
    }

    private static StructureDesignInfo Info(StructureDesign d, string? agentName) => new(
        d.Id, d.Name, d.Description, d.Version, d.CreatedAt, d.UpdatedAt, d.UsedAt, d.UniverseId, d.AgentTokenId, agentName);
}
