using System.Globalization;
using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// What the year / month / day / time controls hold while a date is being entered, and the ISO 8601 text they make
/// (<see cref="PartialDate"/>). Each part needs the one before it, so the controls can never make an invalid date: a month waits
/// for a year, a day for a month, a time for a day. The rules live here, the component only draws them.
/// </summary>
public sealed class DateEntry
{
    /// <summary>The year as typed; only 1–9999 makes a date.</summary>
    public string Year { get; set; } = "";

    /// <summary>1–12, or 0 for none.</summary>
    public int Month { get; set; }

    /// <summary>1–31, or 0 for none.</summary>
    public int Day { get; set; }

    /// <summary>"HH:mm" or "HH:mm:ss" (what a time box gives), or "" for none.</summary>
    public string Time { get; set; } = "";

    public bool HasYear => int.TryParse(Year, NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 1 and <= 9999;

    public bool CanPickMonth => HasYear;

    public bool CanPickDay => HasYear && Month > 0;

    public bool CanPickTime => CanPickDay && Day > 0;

    /// <summary>The days the chosen month has in the chosen year (leap years included), or 31 before a month is chosen.</summary>
    public int DaysInMonth => HasYear && Month > 0 ? DateTime.DaysInMonth(int.Parse(Year, CultureInfo.InvariantCulture), Month) : 31;

    /// <summary>The entry for ISO text; empty or invalid text gives an empty entry.</summary>
    public static DateEntry From(string? text)
    {
        var entry = new DateEntry();
        if (!PartialDate.TryParse(text, out var parts))
        {
            return entry;
        }

        entry.Year = parts.Year.ToString(CultureInfo.InvariantCulture);
        entry.Month = parts.Month;
        entry.Day = parts.Day;
        if (parts.Hour is { } hour)
        {
            var time = $"{hour:D2}:{parts.Minute ?? 0:D2}";
            entry.Time = parts.Second is { } second ? $"{time}:{second:D2}" : time;
        }

        return entry;
    }

    /// <summary>Drops what no longer belongs: a part without the one before it, and a day the month doesn't have.</summary>
    public void Normalize()
    {
        if (!CanPickMonth)
        {
            Month = 0;
        }

        if (!CanPickDay)
        {
            Day = 0;
        }
        else if (Day > DaysInMonth)
        {
            Day = DaysInMonth;
        }

        if (!CanPickTime)
        {
            Time = "";
        }
    }

    /// <summary>The ISO 8601 text, as much as is entered: "" without a year.</summary>
    public string ToText()
    {
        Normalize();
        if (!HasYear)
        {
            return "";
        }

        int? hour = null, minute = null, second = null;
        if (Time.Length > 0)
        {
            var parts = Time.Split(':');
            hour = int.Parse(parts[0], CultureInfo.InvariantCulture);
            minute = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
            second = parts.Length > 2 ? int.Parse(parts[2], CultureInfo.InvariantCulture) : null;
        }

        return new PartialDate.Parts(int.Parse(Year, CultureInfo.InvariantCulture), Month, Day, hour, minute, second).ToString();
    }
}
