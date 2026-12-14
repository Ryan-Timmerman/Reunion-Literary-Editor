using System.Globalization;

namespace ReunionLiterary.Core.Text;

/// <summary>
/// What the editor's status bar and the history list show about a word count (F-45, F-47.1): pages, read
/// time, and the "+250" delta. The words come from <see cref="WordCounter"/> (R-13); the rates are the
/// universe's <c>WordsPerPage</c> and <c>WordsPerMinute</c> settings (A.9).
/// </summary>
public static class DocumentMetrics
{
    /// <summary>TRWEdit3's page size, and the default of the <c>WordsPerPage</c> setting.</summary>
    public const int DefaultWordsPerPage = 350;

    /// <summary>TRWEdit3's reading speed, and the default of the <c>WordsPerMinute</c> setting.</summary>
    public const int DefaultWordsPerMinute = 357;

    /// <summary>
    /// The longest document HTML the editor will save, in characters. The web host's SignalR message limit is 2 MB
    /// and the editor sends the whole document on every change (Phase 0), so a document must stay well below it
    /// even when every character takes three bytes.
    /// </summary>
    public const int MaxHtmlLength = 500_000;

    /// <summary>Pages for <paramref name="words"/>, to one decimal place ("12.3").</summary>
    public static double Pages(int words, int wordsPerPage = DefaultWordsPerPage)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(words);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(wordsPerPage);
        return Math.Round((double)words / wordsPerPage, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>The pages as shown: "12.3", and "0" for none, in the invariant culture's digits with the current culture's separator.</summary>
    public static string FormatPages(double pages, IFormatProvider? culture = null) => pages.ToString("0.#", culture ?? CultureInfo.CurrentCulture);

    /// <summary>
    /// How long <paramref name="words"/> take to read (F-45.3): "&lt; 1 Minute", "42 Minutes", "3 Hours 5 Minutes",
    /// and past a day a suggestion to split the document.
    /// </summary>
    public static string ReadTime(int words, int wordsPerMinute = DefaultWordsPerMinute)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(words);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(wordsPerMinute);
        var minutes = (int)Math.Min(words / (double)wordsPerMinute, int.MaxValue);
        if (minutes < 1)
        {
            return "< 1 Minute";
        }

        if (minutes >= 24 * 60)
        {
            return "> 1 day. You really should split up this document";
        }

        if (minutes < 60)
        {
            return minutes == 1 ? "1 Minute" : $"{minutes} Minutes";
        }

        var hours = minutes / 60;
        var rest = minutes % 60;
        var hoursText = hours == 1 ? "1 Hour" : $"{hours} Hours";
        return rest == 0 ? hoursText : rest == 1 ? $"{hoursText} 1 Minute" : $"{hoursText} {rest} Minutes";
    }

    /// <summary>A word count with thousands separators ("12,345").</summary>
    public static string FormatWords(int words, IFormatProvider? culture = null) => words.ToString("N0", culture ?? CultureInfo.CurrentCulture);

    /// <summary>A change in words with its sign ("+250", "-12", "±0"), as the status bar shows it (F-45.1).</summary>
    public static string FormatDelta(int delta, IFormatProvider? culture = null) =>
        delta == 0 ? "±0" : (delta > 0 ? "+" : "-") + Math.Abs((long)delta).ToString("N0", culture ?? CultureInfo.CurrentCulture);

    /// <summary>A change in pages with its sign.</summary>
    public static string FormatPagesDelta(double delta, IFormatProvider? culture = null) =>
        delta == 0 ? "±0" : (delta > 0 ? "+" : "-") + Math.Abs(delta).ToString("0.#", culture ?? CultureInfo.CurrentCulture);

    /// <summary>
    /// Whether two versions of a document's HTML are the same for "has it changed?" (F-43.3): a run of whitespace
    /// (spaces, line breaks, non-breaking spaces) counts as one, and whitespace at the start and end doesn't count,
    /// because the editor reformats its HTML and the user shouldn't be asked to save for that. Letter case counts,
    /// and so does whether there is whitespace at all: "john" to "John", "alot" to "a lot" and "every one" to
    /// "everyone" are changes the user must be able to save, and a draft must keep.
    /// </summary>
    public static bool SameContent(string? a, string? b)
    {
        var x = a ?? "";
        var y = b ?? "";
        var i = SkipWhitespace(x, 0);
        var j = SkipWhitespace(y, 0);
        while (i < x.Length && j < y.Length)
        {
            var spaceX = char.IsWhiteSpace(x[i]);
            if (spaceX != char.IsWhiteSpace(y[j]))
            {
                return false;
            }

            if (spaceX)
            {
                i = SkipWhitespace(x, i);
                j = SkipWhitespace(y, j);
            }
            else if (x[i] == y[j])
            {
                i++;
                j++;
            }
            else
            {
                return false;
            }
        }

        return SkipWhitespace(x, i) == x.Length && SkipWhitespace(y, j) == y.Length;
    }

    private static int SkipWhitespace(string text, int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from]))
        {
            from++;
        }

        return from;
    }
}
