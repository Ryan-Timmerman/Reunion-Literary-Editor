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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Sort keys compare byte by byte (A.6); PostgreSQL's default collation is language-aware.
        modelBuilder.Entity<NodeRevision>().Property(x => x.Sort).UseCollation("C");
    }
}
