namespace ReunionLiterary.UI.Model;

/// <summary>
/// The moments a universe changed (F-108.2) as the time-travel view steps through them: the one before and after a time, the first and last,
/// and the days with edits in the viewer's own time zone ("12 December: 14 changes"). Plain C#; the data comes from
/// <c>SnapshotService.GetEditTimelineAsync</c>.
/// </summary>
public sealed class EditTimeline
{
    private readonly IReadOnlyList<DateTime> _times;
    private readonly TimeZoneInfo _zone;

    /// <param name="times">UTC, oldest first, no duplicates.</param>
    /// <param name="zone">The viewer's time zone, for grouping by day; the machine's by default.</param>
    public EditTimeline(IReadOnlyList<DateTime> times, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(times);
        _times = times;
        _zone = zone ?? TimeZoneInfo.Local;
    }

    /// <summary>The viewer's time zone.</summary>
    public TimeZoneInfo Zone => _zone;

    /// <summary>Whether anything was ever recorded.</summary>
    public bool IsEmpty => _times.Count == 0;

    /// <summary>The first change (the universe's creation).</summary>
    public DateTime? First => _times.Count == 0 ? null : _times[0];

    /// <summary>The latest change.</summary>
    public DateTime? Last => _times.Count == 0 ? null : _times[^1];

    /// <summary>
    /// <paramref name="at"/> held between the first and the latest change: nothing existed before the first, and nothing happened
    /// after the last, so a later time shows the same state. Unchanged if the timeline is empty.
    /// </summary>
    public DateTime Clamp(DateTime at) => IsEmpty ? at : at < _times[0] ? _times[0] : at > _times[^1] ? _times[^1] : at;

    /// <summary>The latest change strictly before <paramref name="at"/>, or null.</summary>
    public DateTime? Previous(DateTime at)
    {
        var index = FirstIndexAtOrAfter(at);
        return index > 0 ? _times[index - 1] : null;
    }

    /// <summary>The earliest change strictly after <paramref name="at"/>, or null.</summary>
    public DateTime? Next(DateTime at)
    {
        var index = FirstIndexAfter(at);
        return index < _times.Count ? _times[index] : null;
    }

    /// <summary>The days that had changes, newest first, each with its last change (the state at the end of that day) and how many changes it had.</summary>
    public IReadOnlyList<EditDay> Days() =>
    [
        .. _times
            .GroupBy(t => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(t, DateTimeKind.Utc), _zone)))
            .Select(g => new EditDay(g.Key, g.Max(), g.Count()))
            .OrderByDescending(d => d.Day),
    ];

    private int FirstIndexAtOrAfter(DateTime at)
    {
        int low = 0, high = _times.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (_times[mid] < at)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }

    private int FirstIndexAfter(DateTime at)
    {
        int low = 0, high = _times.Count;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (_times[mid] <= at)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low;
    }
}

/// <summary>A day with changes (<see cref="EditTimeline.Days"/>): the day in the viewer's time zone, its last change in UTC, and the number of changes.</summary>
public sealed record EditDay(DateOnly Day, DateTime LastChange, int Changes);
