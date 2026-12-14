using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>The minimal <c>Users</c> rows (A.2) that attribution columns point at.</summary>
public sealed class UserService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>
    /// Adds the user if there's no row for <paramref name="userId"/> yet; otherwise keeps the
    /// existing row. Local apps call it on startup for their one local user.
    /// </summary>
    public async Task EnsureAsync(Guid userId, string displayName, CancellationToken ct = default)
    {
        // Runs at startup and at first-run setup, before anyone is signed in (A.11).
        await using var db = await OpenSystemAsync(ct).ConfigureAwait(false);
        if (await db.Users.AnyAsync(u => u.Id == userId, ct).ConfigureAwait(false))
        {
            return;
        }

        db.Users.Add(new User { Id = userId, DisplayName = displayName, CreatedAt = UtcTime.Now(Deps.Clock) });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Display names for attribution ("edited by"), by user ID.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> GetDisplayNamesAsync(IEnumerable<Guid> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct).ConfigureAwait(false);
    }
}
