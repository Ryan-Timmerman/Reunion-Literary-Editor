namespace ReunionLiterary.Core.Time;

/// <summary>
/// UTC timestamp rules (A.1, "Timestamps (UTC)"). Every stored timestamp is UTC and has
/// microsecond precision, because PostgreSQL's <c>timestamptz</c> stores microseconds:
/// a value with finer ticks would not round-trip, and two revisions one tick apart would collapse.
/// </summary>
public static class UtcTime
{
    /// <summary>One microsecond, the smallest step between two stored timestamps.</summary>
    public static readonly TimeSpan Resolution = TimeSpan.FromTicks(TimeSpan.TicksPerMicrosecond);

    /// <summary>The current UTC time from <paramref name="clock"/>, truncated to microseconds.</summary>
    public static DateTime Now(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        return Truncate(clock.GetUtcNow().UtcDateTime);
    }

    /// <summary>Truncates a UTC value to whole microseconds. Throws if the value isn't UTC.</summary>
    public static DateTime Truncate(DateTime utc)
    {
        EnsureUtc(utc);
        return new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMicrosecond), DateTimeKind.Utc);
    }

    /// <summary>Throws unless <paramref name="value"/> has <see cref="DateTimeKind.Utc"/>.</summary>
    public static void EnsureUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException($"Timestamps must be UTC; got DateTimeKind.{value.Kind}.", nameof(value));
        }
    }

    /// <summary>
    /// The <c>ValidFrom</c> for a new revision in a row chain (A.1 "Monotonic per row chain"):
    /// <paramref name="now"/>, unless the previous revision is at or after it (clock skew,
    /// or two saves within one microsecond), in which case the previous value plus one microsecond.
    /// </summary>
    public static DateTime NextValidFrom(DateTime? previousValidFrom, DateTime now)
    {
        var current = Truncate(now);
        if (previousValidFrom is not { } previous)
        {
            return current;
        }

        previous = Truncate(previous);
        return current > previous ? current : previous + Resolution;
    }
}
