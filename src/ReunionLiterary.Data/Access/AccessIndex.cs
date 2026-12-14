using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Access;

/// <summary>One user's role in one universe changing, as the recompute found it (W-03.8 notifies on a drop).</summary>
public sealed record AccessChange(Guid UniverseId, Guid UserId, UniverseRole OldRole, UniverseRole NewRole)
{
    /// <summary>Whether the user now has less access than before (including none).</summary>
    public bool IsReduction => NewRole < OldRole;
}

/// <summary>
/// Keeps <c>UniverseAccess</c> in step with owners, grants, group memberships and the set of users (A.2). Every change
/// to one of those calls it in the same transaction, so the table, the app's access checks and the RLS policies always
/// agree. The local apps have no sharing: <see cref="NoAccessIndex"/> does nothing.
/// </summary>
public interface IAccessIndex
{
    /// <summary>Recomputes every user's role in these universes. Returns what changed.</summary>
    Task<IReadOnlyList<AccessChange>> RecomputeUniversesAsync(ReunionDbContext db, IEnumerable<Guid> universeIds, CancellationToken ct);

    /// <summary>Recomputes the universes shared with a group, after its membership changed.</summary>
    Task<IReadOnlyList<AccessChange>> RecomputeGroupAsync(ReunionDbContext db, Guid groupId, CancellationToken ct);

    /// <summary>Recomputes the universes shared with everyone, after a user was added.</summary>
    Task<IReadOnlyList<AccessChange>> RecomputeEveryoneAsync(ReunionDbContext db, CancellationToken ct);

    /// <summary>Recomputes every universe a user owns, was granted, or reaches through a group or Everyone (a new account, a removed user).</summary>
    Task<IReadOnlyList<AccessChange>> RecomputeUserAsync(ReunionDbContext db, Guid userId, CancellationToken ct);
}

/// <summary>The local apps' index: no sharing, so nothing to keep.</summary>
public sealed class NoAccessIndex : IAccessIndex
{
    private static readonly Task<IReadOnlyList<AccessChange>> None = Task.FromResult<IReadOnlyList<AccessChange>>([]);

    public Task<IReadOnlyList<AccessChange>> RecomputeUniversesAsync(ReunionDbContext db, IEnumerable<Guid> universeIds, CancellationToken ct) => None;

    public Task<IReadOnlyList<AccessChange>> RecomputeGroupAsync(ReunionDbContext db, Guid groupId, CancellationToken ct) => None;

    public Task<IReadOnlyList<AccessChange>> RecomputeEveryoneAsync(ReunionDbContext db, CancellationToken ct) => None;

    public Task<IReadOnlyList<AccessChange>> RecomputeUserAsync(ReunionDbContext db, Guid userId, CancellationToken ct) => None;
}

/// <summary>
/// The server's index: the <c>reunion_recompute_*</c> SQL functions apply W-03.4 and write <c>UniverseAccess</c> (A.11), so the table
/// can only ever be written by the rule. <see cref="AccessRules"/> is the same rule in C#, which the tests check the SQL against.
/// PostgreSQL only: the tables aren't in the SQLite model.
/// </summary>
public sealed class ServerAccessIndex : IAccessIndex
{
    public Task<IReadOnlyList<AccessChange>> RecomputeUniversesAsync(ReunionDbContext db, IEnumerable<Guid> universeIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(universeIds);
        var ids = universeIds.Distinct().ToArray();
        return ids.Length == 0
            ? Task.FromResult<IReadOnlyList<AccessChange>>([])
            : ReadAsync(db.Database.SqlQuery<ChangeRow>($"SELECT out_universe AS \"UniverseId\", out_user AS \"UserId\", out_old AS \"OldRole\", out_new AS \"NewRole\" FROM reunion_recompute_universes({ids})"), ct);
    }

    public Task<IReadOnlyList<AccessChange>> RecomputeGroupAsync(ReunionDbContext db, Guid groupId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return ReadAsync(db.Database.SqlQuery<ChangeRow>($"SELECT out_universe AS \"UniverseId\", out_user AS \"UserId\", out_old AS \"OldRole\", out_new AS \"NewRole\" FROM reunion_recompute_group({groupId})"), ct);
    }

    public Task<IReadOnlyList<AccessChange>> RecomputeEveryoneAsync(ReunionDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return ReadAsync(db.Database.SqlQuery<ChangeRow>($"SELECT out_universe AS \"UniverseId\", out_user AS \"UserId\", out_old AS \"OldRole\", out_new AS \"NewRole\" FROM reunion_recompute_everyone()"), ct);
    }

    public Task<IReadOnlyList<AccessChange>> RecomputeUserAsync(ReunionDbContext db, Guid userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        return ReadAsync(db.Database.SqlQuery<ChangeRow>($"SELECT out_universe AS \"UniverseId\", out_user AS \"UserId\", out_old AS \"OldRole\", out_new AS \"NewRole\" FROM reunion_recompute_user({userId})"), ct);
    }

    private static async Task<IReadOnlyList<AccessChange>> ReadAsync(IQueryable<ChangeRow> rows, CancellationToken ct)
    {
        var list = await rows.ToListAsync(ct).ConfigureAwait(false);
        return [.. list.Select(r => new AccessChange(r.UniverseId, r.UserId, (UniverseRole)r.OldRole, (UniverseRole)r.NewRole))];
    }

    /// <summary>One row the recompute functions return.</summary>
    private sealed class ChangeRow
    {
        public Guid UniverseId { get; set; }
        public Guid UserId { get; set; }
        public int OldRole { get; set; }
        public int NewRole { get; set; }
    }
}
