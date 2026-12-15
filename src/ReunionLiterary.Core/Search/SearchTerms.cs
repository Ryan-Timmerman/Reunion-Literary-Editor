using System.Text;

namespace ReunionLiterary.Core.Search;

/// <summary>
/// What a person typed into the search box, reduced to words (F-60, A.8). Both providers search with the same words, so a
/// query means the same on SQLite and on PostgreSQL, and nothing the person typed can reach either database's own query syntax:
/// only letters and digits survive, so there are no operators, quotes or wildcards to escape.
/// </summary>
/// <remarks>
/// Every word must appear (AND), in any order, and the last word also matches longer words, so a result list fills in while
/// someone types. Phrases and "or" are not supported yet.
/// </remarks>
public sealed class SearchTerms
{
    /// <summary>More words than this are ignored: a longer query only gets slower.</summary>
    public const int MaxWords = 12;

    /// <summary>A word longer than this is cut off.</summary>
    public const int MaxWordLength = 64;

    private SearchTerms(IReadOnlyList<string> words) => Words = words;

    /// <summary>The words, lower case, in the order typed. Empty when there is nothing to search for.</summary>
    public IReadOnlyList<string> Words { get; }

    public bool IsEmpty => Words.Count == 0;

    /// <summary>Splits <paramref name="text"/> into words at anything that is not a letter or digit.</summary>
    public static SearchTerms Parse(string? text)
    {
        var words = new List<string>();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var word = new StringBuilder();
            foreach (var rune in text.EnumerateRunes())
            {
                if (Rune.IsLetterOrDigit(rune))
                {
                    if (word.Length < MaxWordLength)
                    {
                        word.Append(Rune.ToLowerInvariant(rune));
                    }

                    continue;
                }

                Flush();
            }

            Flush();

            void Flush()
            {
                if (word.Length > 0 && words.Count < MaxWords)
                {
                    words.Add(word.ToString());
                }

                word.Clear();
            }
        }

        return new SearchTerms(words);
    }

    /// <summary>The query for SQLite FTS5: <c>"one" "two"*</c> (a space between phrases means AND).</summary>
    public string ToFts5Query() =>
        string.Join(' ', Words.Select((w, i) => i == Words.Count - 1 ? $"\"{w}\"*" : $"\"{w}\""));

    /// <summary>The query for PostgreSQL <c>to_tsquery</c>: <c>'one' &amp; 'two':*</c>.</summary>
    public string ToTsQuery() =>
        string.Join(" & ", Words.Select((w, i) => i == Words.Count - 1 ? $"'{w}':*" : $"'{w}'"));
}
