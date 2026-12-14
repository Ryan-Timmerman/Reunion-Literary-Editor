using Microsoft.EntityFrameworkCore;

namespace ReunionLiterary.Data.Sqlite;

/// <summary>
/// Finds the user of a local database (the local apps and <c>reunion import</c>), which has no sign-in:
/// its one local user is the first user row (A.2 <c>Users</c>).
/// </summary>
public static class LocalUsers
{
    /// <summary>
    /// The users in the database at <paramref name="connectionString"/>, oldest first; empty if the
    /// database doesn't exist yet or has no tables.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> FindAsync(string connectionString, CancellationToken ct = default)
    {
        var options = new DbContextOptionsBuilder<SqliteReunionDbContext>().UseSqlite(connectionString).Options;
        await using var db = new SqliteReunionDbContext(options);
        if (!await db.Database.CanConnectAsync(ct).ConfigureAwait(false)
            || !(await db.Database.GetAppliedMigrationsAsync(ct).ConfigureAwait(false)).Any())
        {
            return [];
        }

        // Ordered in C#: SQLite stores timestamps as text through a value converter.
        var users = await db.Users.AsNoTracking().Select(u => new { u.Id, u.CreatedAt }).ToListAsync(ct).ConfigureAwait(false);
        return [.. users.OrderBy(u => u.CreatedAt).ThenBy(u => u.Id).Select(u => u.Id)];
    }
}
