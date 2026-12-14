using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Access;

/// <summary>
/// The server's access check (W-03.10): reads the user's row in <c>UniverseAccess</c> every time, so a revoked grant stops
/// working at once (W-03.8). A server administrator has no special access to a universe's content: they must grant
/// themselves a role first, which is recorded (W-03.6).
/// </summary>
public sealed class ServerUniverseAccess(IDbContextFactory<ReunionDbContext> dbFactory, ICurrentUser user) : IUniverseAccess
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
            .Select(r => (UniverseRole?)r.Role).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return role ?? UniverseRole.None;
    }

    public async ValueTask<UniverseAccessScope?> GetScopeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken).ConfigureAwait(false);
        var userId = user.UserId;
        var roles = await db.Set<UniverseAccessRow>().AsNoTracking()
            .Where(r => r.UserId == userId)
            .ToDictionaryAsync(r => r.UniverseId, r => r.Role, cancellationToken).ConfigureAwait(false);
        return UniverseAccessScope.Of(roles);
    }

    private async Task<ReunionDbContext> OpenAsync(CancellationToken ct)
    {
        var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.SetSessionUser(user.UserId, user.IsServerAdmin);
        return db;
    }
}
