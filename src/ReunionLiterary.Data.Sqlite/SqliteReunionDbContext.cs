using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using ReunionLiterary.Core.Time;

namespace ReunionLiterary.Data.Sqlite;

/// <summary>The local apps' database (R-14). Owns the SQLite migrations.</summary>
public class SqliteReunionDbContext(DbContextOptions<SqliteReunionDbContext> options) : ReunionDbContext(options)
{
    protected override object ToDbTimestamp(DateTime utc) => UtcTextConverter.Format(utc);

    // SQLITE_CONSTRAINT_UNIQUE (2067). The primary key variant (1555) is left out on purpose.
    protected override bool IsUniqueViolation(DbUpdateException exception) =>
        exception?.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 };

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        base.ConfigureConventions(configurationBuilder);

        // SQLite has no timestamp type ("Timestamps (UTC)"): store fixed-width UTC text.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcTextConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcTextConverter>();
    }
}

/// <summary>
/// Stores a UTC timestamp as fixed-width ISO-8601 text with microseconds, e.g.
/// <c>2026-12-13T09:30:00.123456Z</c>, so text order equals time order, and reads it back with
/// <see cref="DateTimeKind.Utc"/>. Writing a non-UTC value throws, as Npgsql does on PostgreSQL.
/// </summary>
public sealed class UtcTextConverter() : ValueConverter<DateTime, string>(v => Format(v), v => Parse(v))
{
    private const string Pattern = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffff'Z'";

    public static string Format(DateTime utc) => UtcTime.Truncate(utc).ToString(Pattern, CultureInfo.InvariantCulture);

    public static DateTime Parse(string text) =>
        DateTime.ParseExact(text, Pattern, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
