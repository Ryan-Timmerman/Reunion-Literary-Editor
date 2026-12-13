namespace ReunionLiterary.Data.Tests.Infrastructure;

/// <summary>A clock the test sets. Unlike FakeTimeProvider it may go backwards, to imitate clock skew (A.1).</summary>
public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;

    public void SetUtcNow(DateTimeOffset value) => _now = value;
}
