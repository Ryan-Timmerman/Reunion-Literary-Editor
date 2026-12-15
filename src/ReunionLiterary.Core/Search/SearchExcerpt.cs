namespace ReunionLiterary.Core.Search;

/// <summary>One stretch of an excerpt, drawn plain or highlighted.</summary>
public readonly record struct ExcerptPart(string Text, bool IsMatch);

/// <summary>A short piece of a document around the first match, split so a page can highlight the matches without parsing HTML.</summary>
public sealed record SearchExcerpt(IReadOnlyList<ExcerptPart> Parts, bool CutAtStart, bool CutAtEnd)
{
    private const int DefaultLength = 220;

    /// <summary>
    /// Cuts about <paramref name="length"/> characters of <paramref name="text"/> around the first word that starts with one of the
    /// search words. It is made here in C#, not by the database (A.13 rule 3): a database excerpt would read the content column, and
    /// couldn't work in an encrypted universe. The databases match on stems ("walked" finds "walking"); this matches the typed words
    /// as the start of a word, trying a shortened form too, so a hit it can't find still shows the start of the text.
    /// </summary>
    public static SearchExcerpt Build(string? text, IReadOnlyList<string> words, int length = DefaultLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new SearchExcerpt([], false, false);
        }

        var needles = Needles(words);
        var first = FirstMatch(text, needles);
        var start = 0;
        if (first > length / 3)
        {
            start = StartOfWordBefore(text, first - length / 3);
        }

        var end = Math.Min(text.Length, start + length);
        end = EndOfWordAfter(text, end);
        var slice = text[start..end].Replace('\n', ' ').Replace('\r', ' ');

        return new SearchExcerpt(Split(slice, needles), start > 0, end < text.Length);
    }

    /// <summary>The words a match may start with: each search word, and a shorter form without a common ending.</summary>
    private static List<string> Needles(IReadOnlyList<string> words)
    {
        var needles = new List<string>();
        foreach (var word in words)
        {
            needles.Add(word);
            foreach (var ending in new[] { "ing", "ed", "es", "s", "ly" })
            {
                if (word.Length - ending.Length >= 3 && word.EndsWith(ending, StringComparison.Ordinal))
                {
                    needles.Add(word[..^ending.Length]);
                    break;
                }
            }
        }

        return needles;
    }

    private static int FirstMatch(string text, List<string> needles)
    {
        var best = -1;
        foreach (var needle in needles)
        {
            var at = IndexOfWordStart(text, needle, 0);
            if (at >= 0 && (best < 0 || at < best))
            {
                best = at;
            }
        }

        return best < 0 ? 0 : best;
    }

    private static int IndexOfWordStart(string text, string needle, int from)
    {
        for (var at = text.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase); at >= 0;
             at = text.IndexOf(needle, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (at == 0 || !char.IsLetterOrDigit(text[at - 1]))
            {
                return at;
            }
        }

        return -1;
    }

    private static List<ExcerptPart> Split(string slice, List<string> needles)
    {
        var parts = new List<ExcerptPart>();
        var plainFrom = 0;
        var i = 0;
        while (i < slice.Length)
        {
            var matchLength = 0;
            if (i == 0 || !char.IsLetterOrDigit(slice[i - 1]))
            {
                foreach (var needle in needles)
                {
                    if (needle.Length > matchLength && string.Compare(slice, i, needle, 0, needle.Length, StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        matchLength = needle.Length;
                    }
                }
            }

            if (matchLength == 0)
            {
                i++;
                continue;
            }

            if (i > plainFrom)
            {
                parts.Add(new ExcerptPart(slice[plainFrom..i], false));
            }

            parts.Add(new ExcerptPart(slice.Substring(i, matchLength), true));
            i += matchLength;
            plainFrom = i;
        }

        if (plainFrom < slice.Length)
        {
            parts.Add(new ExcerptPart(slice[plainFrom..], false));
        }

        return parts;
    }

    private static int StartOfWordBefore(string text, int at)
    {
        while (at > 0 && !char.IsWhiteSpace(text[at - 1]))
        {
            at--;
        }

        return at;
    }

    private static int EndOfWordAfter(string text, int at)
    {
        while (at < text.Length && !char.IsWhiteSpace(text[at]))
        {
            at++;
        }

        return at;
    }
}
