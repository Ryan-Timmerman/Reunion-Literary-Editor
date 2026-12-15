using System.Globalization;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// A date and time as far as it is known, always in ISO 8601 terms (extended format, reduced precision): <c>1955</c>,
/// <c>1955-06</c>, <c>1955-06-12</c>, <c>1955-06-12T14</c>, <c>1955-06-12T14:30</c> or <c>1955-06-12T14:30:45</c>. These are the
/// dates of a timed relationship ("married 1955–1980"); they are not when a row was written, which is what <c>ValidFrom</c> /
/// <c>ValidTo</c> mean.
/// <para>
/// ISO 8601 is the one internal representation, however a date is shown or entered: stored, compared and sorted as ISO text. A world
/// with its own calendar may one day show and take its own months and years, but what is kept and ordered is always the ISO
/// moment (see "Later expansion: custom calendar systems" in the spec). The time has no zone: it is the time on the clock of
/// wherever it happened, which is all a family history can say.
/// </para>
/// </summary>
public static class PartialDate
{
    /// <summary>The parts of a valid date; <see cref="Month"/> and <see cref="Day"/> are 0, and the time parts null, when not given.</summary>
    public readonly record struct Parts(int Year, int Month, int Day, int? Hour, int? Minute, int? Second)
    {
        /// <summary>The canonical ISO 8601 text.</summary>
        public override string ToString()
        {
            var text = Year.ToString("D4", CultureInfo.InvariantCulture);
            if (Month == 0)
            {
                return text;
            }

            text += "-" + Month.ToString("D2", CultureInfo.InvariantCulture);
            if (Day == 0)
            {
                return text;
            }

            text += "-" + Day.ToString("D2", CultureInfo.InvariantCulture);
            if (Hour is not { } hour)
            {
                return text;
            }

            text += "T" + hour.ToString("D2", CultureInfo.InvariantCulture);
            if (Minute is not { } minute)
            {
                return text;
            }

            text += ":" + minute.ToString("D2", CultureInfo.InvariantCulture);
            return Second is { } second ? text + ":" + second.ToString("D2", CultureInfo.InvariantCulture) : text;
        }
    }

    /// <summary>Whether <paramref name="text"/> is empty (unknown) or a valid ISO 8601 date, with or without a time.</summary>
    public static bool IsValid(string? text) => string.IsNullOrEmpty(text) || TryParse(text, out _);

    /// <summary>
    /// Splits a valid date into its parts. Empty text is not a date. The text must be canonical: four-digit year, two-digit
    /// everything else, <c>-</c> between date parts, <c>T</c> before the time, <c>:</c> between time parts, no zone.
    /// </summary>
    public static bool TryParse(string? text, out Parts parts)
    {
        parts = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var halves = text.Split('T');
        if (halves.Length > 2)
        {
            return false;
        }

        var date = halves[0].Split('-');
        if (date.Length > 3 || date[0].Length != 4 || !TryNumber(date[0], out var year) || year < 1)
        {
            return false;
        }

        int month = 0, day = 0;
        if (date.Length >= 2 && !TryTwoDigits(date[1], 1, 12, out month))
        {
            return false;
        }

        if (date.Length == 3 && (!TryTwoDigits(date[2], 1, DateTime.DaysInMonth(year, month), out day)))
        {
            return false;
        }

        int? hour = null, minute = null, second = null;
        if (halves.Length == 2)
        {
            // A time needs a whole date to belong to, and at least its hour.
            var time = halves[1].Split(':');
            if (day == 0 || time.Length > 3 || !TryTwoDigits(time[0], 0, 23, out var h))
            {
                return false;
            }

            hour = h;
            if (time.Length >= 2)
            {
                if (!TryTwoDigits(time[1], 0, 59, out var m))
                {
                    return false;
                }

                minute = m;
            }

            if (time.Length == 3)
            {
                if (!TryTwoDigits(time[2], 0, 59, out var sec))
                {
                    return false;
                }

                second = sec;
            }
        }

        parts = new Parts(year, month, day, hour, minute, second);
        return true;
    }

    /// <summary>
    /// Whether <paramref name="start"/> is later than <paramref name="end"/>, comparing the ISO text only as far as both say: 1955-06
    /// and 1955 don't conflict. ISO 8601 in this form orders correctly as plain ordinal text. An unknown date never conflicts.
    /// </summary>
    public static bool IsAfter(string? start, string? end)
    {
        if (string.IsNullOrEmpty(start) || string.IsNullOrEmpty(end))
        {
            return false;
        }

        var length = Math.Min(start.Length, end.Length);
        return string.CompareOrdinal(start, 0, end, 0, length) > 0;
    }

    /// <summary>"1955 – 1980", "1955 –" (still going), "– 1980", or "" when neither is known; one date when both are the same. Dates are shown as their ISO text.</summary>
    public static string Describe(string? start, string? end)
    {
        var from = start ?? "";
        var to = end ?? "";
        if (from.Length == 0 && to.Length == 0)
        {
            return "";
        }

        if (from == to)
        {
            return from;
        }

        return from.Length == 0 ? $"– {to}" : to.Length == 0 ? $"{from} –" : $"{from} – {to}";
    }

    private static bool TryTwoDigits(string text, int min, int max, out int value)
    {
        value = 0;
        return text.Length == 2 && TryNumber(text, out value) && value >= min && value <= max;
    }

    private static bool TryNumber(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
}
