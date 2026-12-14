using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Postgres;

/// <summary>The server's database (R-14). Owns the PostgreSQL migrations.</summary>
/// <remarks>Timestamps map to <c>timestamptz</c>; Npgsql only accepts UTC values for it, which enforces the UTC rule.</remarks>
public class PostgresReunionDbContext(DbContextOptions<PostgresReunionDbContext> options) : ReunionDbContext(options)
{
    // Primary keys are named PK_<table> by EF; a collision there is a bug, not a conflict.
    protected override bool IsUniqueViolation(DbUpdateException exception) =>
        exception?.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && pg.ConstraintName?.StartsWith("PK_", StringComparison.Ordinal) != true;

    /// <summary>
    /// A transaction-scoped advisory lock keyed on the universe (A.1 "Concurrent writes"). The key is
    /// the UUID's last 8 bytes, which are random in a UUIDv7; two universes sharing a key would only
    /// wait for each other.
    /// </summary>
    protected override async Task LockUniverseAsync(Guid universeId, CancellationToken ct)
    {
        var key = BitConverter.ToInt64(universeId.ToByteArray(), 8);
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", ct).ConfigureAwait(false);
    }

    /// <summary>The audience lock (see <see cref="ReunionDbContext.LockAudienceAsync"/>): a different key space from universe locks.</summary>
    protected override async Task LockAudienceAsync(Guid? audienceId, CancellationToken ct)
    {
        var name = audienceId is { } id ? "reunion:group:" + id.ToString("N") : "reunion:everyone";
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct).ConfigureAwait(false);
    }

    /// <summary>Deletes a universe in the <c>reunion_delete_universe</c> function, which checks for itself that the caller administers the server (A.11).</summary>
    protected override async Task<bool> TryDeleteUniverseRowsAsync(
        Guid universeId, string filterKey, string viewKey, string selectionPrefix, string lastUniverseKey, CancellationToken ct)
    {
        await Database.ExecuteSqlAsync(
            $"SELECT reunion_delete_universe({universeId}, {filterKey}, {viewKey}, {selectionPrefix}, {lastUniverseKey})", ct).ConfigureAwait(false);
        return true;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Accounts, groups and sharing exist only on the server (A.2 "Access control", A.10).
        AccessModel.Configure(modelBuilder);

        // Sort keys compare byte by byte (A.6); PostgreSQL's default collation is language-aware.
        modelBuilder.Entity<NodeRevision>().Property(x => x.Sort).UseCollation("C");
    }
}
