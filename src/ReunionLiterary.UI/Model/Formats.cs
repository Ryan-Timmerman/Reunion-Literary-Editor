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
    /// How long ago a UTC time was ("just now", "5 minutes ago", "3 days ago", then the date). Relative
    /// times need no time zone, so the web server and the local apps show the same thing.
    /// </summary>
    public static string Ago(DateTime utc, DateTime nowUtc)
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
            _ => utc.ToString("d MMM yyyy", CultureInfo.CurrentCulture),
        };
    }
}
