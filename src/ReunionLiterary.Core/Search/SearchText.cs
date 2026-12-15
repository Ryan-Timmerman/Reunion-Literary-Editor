using System.Globalization;
using System.Text;

namespace ReunionLiterary.Core.Search;

/// <summary>
/// The one text pipeline of full-text search (A.8), used for what is indexed and for what is typed, on both providers, so the two
/// always agree: unicode-decompose, drop accents, lower-case, and treat everything that is not a letter or a digit as a space. Neither
/// database's own parser or stop-word list is involved (PostgreSQL's reads "cat/dog" as a path and drops "will" as a stop word).
/// </summary>
public static class SearchText
{
    /// <summary>A word longer than this is cut off, in the index and in a query alike.</summary>
    public const int MaxWordLength = 64;

    /// <summary>
    /// The most UTF-8 bytes of index text one document, name or description contributes. A PostgreSQL <c>tsvector</c> holds at most
    /// 1,048,575 bytes and its size is about that of its text, even for text that never repeats a word; text past the limit isn't searchable.
    /// </summary>
    public const int MaxIndexBytes = 600_000;

    /// <summary>
    /// The version of this pipeline: <see cref="Words"/>, <see cref="IndexText"/> and <see cref="PorterStemmer"/>. Change any of them and
    /// raise it, so the next start rebuilds every index the old pipeline wrote.
    /// </summary>
    public const int IndexVersion = 1;

    /// <summary>The words of <paramref name="text"/>: lower case, no accents, letters and digits only, each at most <see cref="MaxWordLength"/> long.</summary>
    public static IReadOnlyList<string> Words(string? text)
    {
        var words = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return words;
        }

        var word = new StringBuilder();
        foreach (var rune in text.EnumerateRunes())
        {
            // Latin, Greek, Cyrillic and their accented forms (below U+2000) are decomposed so the accent can be dropped; marks typed on
            // their own (a decomposed "é") are dropped the same way, so both spellings give the same word.
            if (rune.Value is >= 0xC0 and < 0x2000)
            {
                foreach (var part in rune.ToString().Normalize(NormalizationForm.FormD).EnumerateRunes())
                {
                    Add(part, word, words);
                }
            }
            else
            {
                Add(rune, word, words);
            }
        }

        Flush(word, words);
        return words;
    }

    private static void Add(Rune part, StringBuilder word, List<string> words)
    {
        if (Rune.GetUnicodeCategory(part) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
        {
            return;
        }

        if (Rune.IsLetterOrDigit(part))
        {
            if (word.Length < MaxWordLength)
            {
                word.Append(Rune.ToLowerInvariant(part));
            }

            return;
        }

        Flush(word, words);
    }

    private static void Flush(StringBuilder word, List<string> words)
    {
        if (word.Length > 0)
        {
            words.Add(word.ToString());
            word.Clear();
        }
    }

    /// <summary>
    /// What a document's, name's or description's text becomes in the index: its words, each followed by its stem when that differs, so
    /// both "walking" and the stem "walk" are searchable. Whole words only, cut at <see cref="MaxIndexBytes"/>, so it never splits a character.
    /// </summary>
    public static string IndexText(string? text)
    {
        var index = new StringBuilder();
        var bytes = 0;
        var stems = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var word in Words(text))
        {
            if (!stems.TryGetValue(word, out var stem))
            {
                stem = PorterStemmer.Stem(word);
                stems[word] = stem;
            }

            var wordBytes = Encoding.UTF8.GetByteCount(word) + 1;
            var stemBytes = stem == word ? 0 : Encoding.UTF8.GetByteCount(stem) + 1;
            if (bytes + wordBytes + stemBytes > MaxIndexBytes)
            {
                break;
            }

            bytes += wordBytes + stemBytes;
            index.Append(word).Append(' ');
            if (stemBytes > 0)
            {
                index.Append(stem).Append(' ');
            }
        }

        return index.ToString();
    }
}
