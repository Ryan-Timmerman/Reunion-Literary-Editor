using System.Globalization;

namespace ReunionLiterary.UI.Model;

/// <summary>How numbers and times read in the UI.</summary>
public static class Formats
{
    /// <summary>"12,345 words", in the user's culture.</summary>
    public static string Words(int words) => Count(words, "word", "words");

    /// <summary>"1 Scene", "12,345 Scenes": a count with the singular or plural name, in the user's culture.</summary>
    public static string Count(int count, string singular, string plural) =>
        count == 1 ? $"1 {singular}" : $"{count.ToString("N0", CultureInfo.CurrentCulture)} {plural}";

    /// <summary>
    /// How long ago a UTC time was ("just now", "5 minutes ago", "3 days ago", then the date). The relative part needs no time zone, so
    /// the web server and the local apps show the same thing; the date it ends in is the one on the viewer's calendar in <paramref name="zone"/>.
    /// </summary>
    public static string Ago(DateTime utc, DateTime nowUtc, TimeZoneInfo zone)
    {
        var span = nowUtc - utc;
        return span switch
        {
            { TotalMinutes: < 1 } => "just now",
            { TotalMinutes: < 2 } => "a minute ago",
            { TotalHours: < 1 } => $"{(int)span.TotalMinutes} minutes ago",
            { TotalHours: < 2 } => "an hour ago",
            { TotalDays: < 1 } => $"{(int)span.TotalHours} hours ago",
            { TotalDays: < 2 } => "yesterday",
            { TotalDays: < 30 } => $"{(int)span.TotalDays} days ago",
            _ => Zoned(utc, zone, "d MMM yyyy"),
        };
    }

    /// <summary>A calendar day, like 5 Dec 2026.</summary>
    public static string Date(DateOnly day) => day.ToString("d MMM yyyy", System.Globalization.CultureInfo.CurrentCulture);

    /// <summary>A UTC time as the viewer's clock reads it in <paramref name="zone"/> ("14:02"), for "Draft saved 14:02" (F-44, F-45).</summary>
    public static string LocalTime(DateTime utc, TimeZoneInfo zone) => Zoned(utc, zone, "t");

    /// <summary>A UTC date and time as the viewer's clock reads it in <paramref name="zone"/> ("14 Dec 2026 14:02"), for the history list (F-47.1).</summary>
    public static string LocalDateTime(DateTime utc, TimeZoneInfo zone) => Zoned(utc, zone, "d MMM yyyy HH:mm");

    // A time the zone cannot show (the calendar's very ends) is shown as the UTC time it is, labelled, rather than failing the page.
    private static string Zoned(DateTime utc, TimeZoneInfo zone, string format)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return ViewerTimeZones.FromUtc(utc, zone) is { } local
            ? local.ToString(format, CultureInfo.CurrentCulture)
            : DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString(format, CultureInfo.CurrentCulture) + " UTC";
    }
}
