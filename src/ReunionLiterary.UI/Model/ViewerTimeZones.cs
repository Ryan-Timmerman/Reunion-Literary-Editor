namespace ReunionLiterary.UI.Model;

/// <summary>
/// The viewer's time zone (F-108, "Timestamps (UTC)"): everything is stored in UTC and shown in the zone of the person looking, so two people
/// in different places read the same moment on their own clocks. Names are IANA ("America/New_York"), which is what is saved in the
/// <c>TimeZone</c> preference and what browsers report; none of these methods ever throws for a name or a time it cannot use.
/// </summary>
public static class ViewerTimeZones
{
    /// <summary>The zone a name means, or null when it is empty, unknown, or the machine has no data for it.</summary>
    public static TimeZoneInfo? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>The IANA name to save for a zone (Windows names are converted where .NET knows the pair; the zone's own name otherwise).</summary>
    public static string IdOf(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.HasIanaId)
        {
            return zone.Id;
        }

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
    }

    /// <summary>The zones to choose from, by their offset then name, each with the name that is saved.</summary>
    public static IReadOnlyList<ZoneChoice> Choices() =>
    [
        .. TimeZoneInfo.GetSystemTimeZones()
            .Select(z => new ZoneChoice(IdOf(z), z.DisplayName, z.BaseUtcOffset))
            .DistinctBy(c => c.Id, StringComparer.Ordinal)
            .OrderBy(c => c.BaseOffset)
            .ThenBy(c => c.Id, StringComparer.Ordinal),
    ];

    /// <summary>
    /// The UTC moment a wall-clock time means in <paramref name="zone"/>, or null when there is none to give. A time the clocks skipped (02:30 when
    /// 02:00 became 03:00) means the first moment after the gap; a time they showed twice (01:30 when 02:00 went back to 01:00) means the later one.
    /// A time at the very end of the calendar that does not fit once converted is refused (null) rather than thrown on.
    /// </summary>
    public static DateTime? ToUtc(DateTime local, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var wall = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        try
        {
            if (zone.IsInvalidTime(wall))
            {
                // The gap is at most a few hours; the first valid minute after it is where the clocks resumed.
                var step = wall;
                for (var minutes = 0; minutes <= 24 * 60 && zone.IsInvalidTime(step); minutes++)
                {
                    step = step.AddMinutes(1);
                }

                if (zone.IsInvalidTime(step))
                {
                    return null;
                }

                // Keep the minute's own sub-minute part out of it: the gap ends on a whole minute.
                wall = new DateTime(step.Year, step.Month, step.Day, step.Hour, step.Minute, 0, DateTimeKind.Unspecified);
            }

            var offset = zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Min() : zone.GetUtcOffset(wall);
            return DateTime.SpecifyKind(wall - offset, DateTimeKind.Utc); // past the calendar's ends this throws, and the catch refuses it
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>
    /// A UTC time as the zone's clock reads it, or null if it cannot be shown (the calendar's very ends). Callers show the UTC time instead of failing.
    /// </summary>
    public static DateTime? FromUtc(DateTime utc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        try
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException or OverflowException)
        {
            return null;
        }
    }
}

/// <summary>A zone offered in the time zone choice: the IANA name that is saved, what to show, and its standard offset (for ordering).</summary>
public sealed record ZoneChoice(string Id, string DisplayName, TimeSpan BaseOffset);
