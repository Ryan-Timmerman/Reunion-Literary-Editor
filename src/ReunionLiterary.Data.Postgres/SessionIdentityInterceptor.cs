using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace ReunionLiterary.Data.Postgres;

/// <summary>
/// Tells PostgreSQL who the context acts for every time a connection is opened (A.11 "Session identity"), so the row-level
/// security policies filter by it. A context with no user clears both settings, so a pooled connection never carries the previous
/// user's identity and the policies match nothing (they fail closed).
/// </summary>
/// <param name="useApplicationRole">Switch to <see cref="ApplicationRole"/> on every connection (except a migration's), so row-level security applies even though the connection string names the owner.</param>
public sealed class SessionIdentityInterceptor(bool useApplicationRole = false) : DbConnectionInterceptor
{
    /// <summary>The restricted role the row-level security policies are written for (created by the <c>RowLevelSecurity</c> migration).</summary>
    public const string ApplicationRole = "reunion_app";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(eventData);
        using var command = Build(connection, eventData);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(eventData);
        var command = Build(connection, eventData);
        await using (command.ConfigureAwait(false))
        {
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private NpgsqlCommand Build(DbConnection connection, ConnectionEndEventData eventData)
    {
        var context = eventData.Context as ReunionDbContext;
        var command = (NpgsqlCommand)connection.CreateCommand();

        // The owner role (and any superuser) is exempt from row-level security. When the app connects as the owner it drops to the
        // restricted role for everything except migrations; a pooled connection is reset first, so nothing carries over.
        var restricted = useApplicationRole && context?.RunAsSchemaOwner != true;
        var role = restricted ? "SET ROLE " + ApplicationRole + "; " : "RESET ROLE; ";
        command.CommandText = role + "SELECT set_config('app.user_id', @user, false), set_config('app.is_admin', @admin, false)";
        command.Parameters.AddWithValue("user", context?.SessionUserId?.ToString("D") ?? string.Empty);
        command.Parameters.AddWithValue("admin", context?.SessionIsAdmin == true ? "true" : "false");
        return command;
    }
}
