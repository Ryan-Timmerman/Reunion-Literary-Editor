using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data.Access;

/// <summary>
/// The guest account behind Global visibility: it makes the guest's <c>Users</c> row, and says whether the server lets visitors in
/// without signing in (<see cref="ServerSettingKeys.AllowGlobalSharing"/>). The web host asks it on every request, before anyone
/// is identified, so it speaks as the server's own system context (A.11) and keeps the answer for a few seconds. Server mode only.
/// </summary>
public sealed class GuestAccessService(IDbContextFactory<ReunionDbContext> dbFactory, IAccessIndex accessIndex, TimeProvider clock)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private long _checkedAt;
    private bool _open;

    /// <summary>Adds the guest's user row if it is missing and gives it its access to the universes that are Global already. Call at startup.</summary>
    public async Task EnsureAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.SetSessionUser(Guid.Empty, isAdmin: true);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        if (!await db.Users.AnyAsync(u => u.Id == GuestAccount.UserId, ct).ConfigureAwait(false))
        {
            db.Users.Add(new User { Id = GuestAccount.UserId, DisplayName = GuestAccount.DisplayName, CreatedAt = UtcTime.Now(clock) });
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        await accessIndex.RecomputeUserAsync(db, GuestAccount.UserId, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Whether visitors who haven't signed in may read the universes that are Global. A failed read counts as closed.</summary>
    public async Task<bool> IsOpenAsync(CancellationToken ct = default)
    {
        var now = clock.GetTimestamp();
        lock (_lock)
        {
            if (_checkedAt != 0 && clock.GetElapsedTime(_checkedAt, now) < CacheFor)
            {
                return _open;
            }
        }

        bool open;
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
            db.SetSessionUser(Guid.Empty, isAdmin: true);
            open = await ServerSettingsService.GetBoolAsync(db, ServerSettingKeys.AllowGlobalSharing, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException)
        {
            open = false;
        }

        lock (_lock)
        {
            _open = open;
            _checkedAt = now;
        }

        return open;
    }

    /// <summary>Forgets the cached answer, so a change to the setting takes effect at once on this server.</summary>
    public void Refresh()
    {
        lock (_lock)
        {
            _checkedAt = 0;
        }
    }
}
