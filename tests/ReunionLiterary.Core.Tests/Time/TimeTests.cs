using ReunionLiterary.Core.Time;

namespace ReunionLiterary.Core.Tests.Time;

public class UtcTimeTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void Now_is_utc_and_truncated_to_microseconds()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.FromHours(2)).AddTicks(1234567));
        var now = UtcTime.Now(clock);
        Assert.Equal(DateTimeKind.Utc, now.Kind);
        Assert.Equal(8, now.Hour);
        Assert.Equal(0, now.Ticks % TimeSpan.TicksPerMicrosecond);
        Assert.Equal(1234560, now.Ticks % TimeSpan.TicksPerSecond);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Non_utc_values_are_rejected(DateTimeKind kind) =>
        Assert.Throws<ArgumentException>(() => UtcTime.Truncate(new DateTime(2026, 1, 1, 0, 0, 0, kind)));

    [Fact]
    public void NextValidFrom_uses_now_when_it_is_later()
    {
        var previous = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var now = previous.AddSeconds(1);
        Assert.Equal(now, UtcTime.NextValidFrom(previous, now));
        Assert.Equal(now, UtcTime.NextValidFrom(null, now));
    }

    [Fact]
    public void NextValidFrom_stays_monotonic_when_the_clock_goes_back_or_stalls()
    {
        var previous = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal(previous + UtcTime.Resolution, UtcTime.NextValidFrom(previous, previous.AddMinutes(-5)));
        Assert.Equal(previous + UtcTime.Resolution, UtcTime.NextValidFrom(previous, previous));

        // Two saves within the same microsecond still get distinct, storable timestamps.
        Assert.Equal(previous + UtcTime.Resolution, UtcTime.NextValidFrom(previous, previous.AddTicks(3)));
    }
}

public class IdsTests
{
    [Fact]
    public void New_ids_are_version_7_and_carry_the_clock_time()
    {
        var at = new DateTimeOffset(2026, 12, 13, 12, 34, 56, 789, TimeSpan.Zero);
        var id = Ids.New(new FixedClock(at));
        Assert.Equal(7, id.Version);
        Assert.Equal(at.UtcDateTime, Ids.GetTimestamp(id));
    }

    [Fact]
    public void Text_form_sorts_in_creation_order()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(0, 100).Select(i => Ids.New(new FixedClock(start.AddMilliseconds(i * 7)))).ToList();
        var text = ids.Select(id => id.ToString()).ToList();
        Assert.Equal(text, text.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void GetTimestamp_rejects_other_versions() =>
        Assert.Throws<ArgumentException>(() => Ids.GetTimestamp(Guid.NewGuid()));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
