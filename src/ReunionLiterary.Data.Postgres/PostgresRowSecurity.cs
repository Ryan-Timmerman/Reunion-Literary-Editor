using Microsoft.EntityFrameworkCore;

namespace ReunionLiterary.Data.Postgres;

/// <summary>A startup check that row-level security really applies to the connections the app uses (A.11).</summary>
public static class PostgresRowSecurity
{
    /// <summary>
    /// Throws if a connection from <paramref name="dbFactory"/> would bypass the policies: it is a superuser or has BYPASSRLS, or it
    /// is (or acts as) the role that owns the tables, which skips them without <c>FORCE ROW LEVEL SECURITY</c>, as it does when the
    /// app connects as the owner and forgets to switch to <c>reunion_app</c>. Also throws if any table of the app's lacks row-level
    /// security, so a table a later migration adds without a policy is noticed at startup. A server that said it enforces the policies
    /// must not run if it doesn't, because every access check would silently depend on the application alone.
    /// </summary>
    public static async Task VerifyEnforcedAsync(IDbContextFactory<ReunionDbContext> dbFactory, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(dbFactory);
        await using var db = await dbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        var bypass = await db.Database
            .SqlQuery<bool>($"SELECT (rolsuper OR rolbypassrls) AS \"Value\" FROM pg_roles WHERE rolname = current_user")
            .SingleAsync(ct).ConfigureAwait(false);
        if (bypass)
        {
            throw new InvalidOperationException(
                "Row-level security would not apply: the database role the server uses is a superuser or has BYPASSRLS. "
                + "Connect as an ordinary role that owns the database (not a superuser).");
        }

        // The owner of a table (or a member of the owning role) isn't subject to its policies.
        var ownsTables = await db.Database
            .SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public' AND c.relname = 'Nodes' AND pg_has_role(current_user, c.relowner, 'USAGE')) AS \"Value\"")
            .SingleAsync(ct).ConfigureAwait(false);
        if (ownsTables)
        {
            throw new InvalidOperationException(
                "Row-level security would not apply: the connections run as the role that owns the tables, which skips the policies. "
                + "The server must switch to the reunion_app role (SET ROLE) on every connection.");
        }

        var missing = await db.Database
            .SqlQuery<string>($"""
                SELECT c.relname AS "Value" FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public' AND c.relkind IN ('r', 'p') AND NOT c.relrowsecurity
                  AND c.relname NOT LIKE 'AspNet%' AND c.relname NOT LIKE '\_\_%MigrationsHistory'
                ORDER BY c.relname
                """)
            .ToListAsync(ct).ConfigureAwait(false);
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "Row-level security is not turned on for: " + string.Join(", ", missing) + ". Apply the database migrations, or add a policy for the new table.");
        }
    }
}
