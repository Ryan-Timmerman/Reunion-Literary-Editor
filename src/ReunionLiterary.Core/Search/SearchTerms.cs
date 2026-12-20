using System.Text.RegularExpressions;

namespace ReunionLiterary.Core.Search;

/// <summary>
/// What a person typed into the search box, reduced to words (F-60, A.8) by <see cref="SearchText"/>, the same pipeline the index
/// text goes through. Both providers search with the same words, so a query means the same on SQLite and on PostgreSQL, and nothing
/// the person typed can reach either database's own query syntax: only letters and digits survive, so there are no operators, quotes
/// or wildcards to escape.
/// </summary>
/// <remarks>
/// Every word must appear (AND), in any order. A word matches as typed or by its stem ("walking" finds "walked"), and the last word
/// also matches the start of longer words, so a result list fills in while someone types ("walki" finds "walking"). Phrases and "or"
/// are not supported yet.
/// </remarks>
public sealed partial class SearchTerms
{
    /// <summary>More words than this are ignored: a longer query only gets slower.</summary>
    public const int MaxWords = 12;

    private SearchTerms(IReadOnlyList<string> words) => Words = words;

    /// <summary>The words, lower case without accents, in the order typed. Empty when there is nothing to search for.</summary>
    public IReadOnlyList<string> Words { get; }

    public bool IsEmpty => Words.Count == 0;

    /// <summary>
    /// Splits <paramref name="text"/> into words at anything that is not a letter or digit, after dropping a possessive "'s": "s" would
    /// otherwise be a word every result needs. Only queries do this; the index keeps both halves.
    /// </summary>
    public static SearchTerms Parse(string? text) => new([.. SearchText.Words(Possessive().Replace(text ?? "", "")).Take(MaxWords)]);

    [GeneratedRegex(@"(?<=[\p{L}\p{M}\p{N}])['\u2019][sS](?![\p{L}\p{M}\p{N}])")]
    private static partial Regex Possessive();

    /// <summary>
    /// The query for SQLite FTS5: <c>("one" OR "on") AND ("two"* OR "two")</c>. The last word is a prefix.
    /// </summary>
    public string ToFts5Query() => string.Join(" AND ", Alternatives((word, isLast) => isLast ? $"\"{word}\"*" : $"\"{word}\"", " OR "));

    /// <summary>The query for PostgreSQL <c>to_tsquery('simple', …)</c>: <c>('one' | 'on') &amp; ('two':* | 'two')</c>.</summary>
    public string ToTsQuery() => string.Join(" & ", Alternatives((word, isLast) => isLast ? $"'{word}':*" : $"'{word}'", " | "));

    /// <summary>One group per word: the word as typed (a prefix for the last), or its stem when that differs.</summary>
    private IEnumerable<string> Alternatives(Func<string, bool, string> term, string or)
    {
        for (var i = 0; i < Words.Count; i++)
        {
            var word = Words[i];
            var stem = PorterStemmer.Stem(word);
            var asTyped = term(word, i == Words.Count - 1);
            yield return stem == word ? asTyped : $"({asTyped}{or}{term(stem, false)})";
        }
    }
}
