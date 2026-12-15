using System.Globalization;
using System.Text;

namespace ReunionLiterary.Core.Manuscripts;

/// <summary>Manuscript formatting (F-17.4) and the title page's rounded word count (F-17.2).</summary>
public static class ManuscriptTypography
{
    /// <summary>
    /// The title page's count: to the nearest 100 below 10,000 words, otherwise to the nearest 500, with thousands separators
    /// ("about 61,500 words").
    /// </summary>
    public static string ApproximateWords(int words, IFormatProvider? culture = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(words);
        var step = words < 10_000 ? 100 : 500;
        var rounded = (long)Math.Round(words / (double)step, MidpointRounding.AwayFromZero) * step;
        return rounded.ToString("N0", culture ?? CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Straight quotes become curly, double spaces become one, and non-breaking spaces become ordinary ones (F-17.4). A quote opens
    /// after the start of a paragraph, a space or an opening bracket or quote, and closes anywhere else (so an apostrophe in
    /// "don't" is a closing single quote, as typesetters write it). After a dash it opens only if a letter or digit follows, because
    /// interrupted speech ends in a dash. <paramref name="before"/> is the character just before the text when it continues a
    /// paragraph (the run before it), and <paramref name="after"/> the first one after it that isn't a quote, so a quote at either
    /// end of an italic run is judged by what is around the run.
    /// </summary>
    public static string Format(string text, char? before = null, char? after = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new StringBuilder(text.Length);
        var previous = before;
        for (var i = 0; i < text.Length; i++)
        {
            var raw = text[i];
            var c = raw == ' ' ? ' ' : raw;
            if (c == ' ' && previous == ' ')
            {
                continue;
            }

            var shown = c switch
            {
                '"' => Opens(previous, text, i, after) ? '“' : '”',
                '\'' => Opens(previous, text, i, after) ? '‘' : '’',
                _ => c,
            };
            result.Append(shown);
            previous = shown;
        }

        return result.ToString();
    }

    /// <summary>Whether a character is a quote, straight or curly.</summary>
    internal static bool IsQuote(char c) => c is '"' or '\'' or '“' or '”' or '‘' or '’';

    private static bool Opens(char? previous, string text, int index, char? after)
    {
        if (previous is '—' or '–')
        {
            var next = index + 1;
            while (next < text.Length && IsQuote(text[next]))
            {
                next++;
            }

            return (next < text.Length ? text[next] : after) is { } c && char.IsLetterOrDigit(c);
        }

        return previous is null || char.IsWhiteSpace(previous.Value) || previous.Value is '(' or '[' or '{' or '“' or '‘';
    }
}
