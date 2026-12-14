using System.Reflection;
using System.Text;

namespace ReunionLiterary.Core.Text;

/// <summary>A name the suggester may match: a node's ID and its name.</summary>
public readonly record struct SuggestionCandidate(Guid NodeId, string Name);

/// <summary>
/// A candidate the document's text mentions. <see cref="MatchedWords"/> of the name's
/// <see cref="NameWords"/> significant words appear in the text; <see cref="IsFullMatch"/> when all do.
/// </summary>
public sealed record Suggestion(Guid NodeId, string Name, int MatchedWords, int NameWords)
{
    public bool IsFullMatch => MatchedWords == NameWords;
}

/// <summary>
/// "Auto" in the References tab (F-53): tokenizes a document's plain text, leaves out the most common English
/// words and punctuation, and matches what remains against the significant words of every referenceable name.
/// A name is suggested when any of its significant words occurs in the text; names with more of their words
/// in the text come first. Pure C# with no I/O, so it works the same in every host and in tests.
/// </summary>
public static class ReferenceSuggester
{
    private const string CommonWordsResource = "ReunionLiterary.Core.Text.CommonWords.txt";

    private static readonly Lazy<IReadOnlySet<string>> s_commonWords = new(LoadCommonWords);

    /// <summary>The words that are never matched (F-53.3); loaded from the bundled resource.</summary>
    public static IReadOnlySet<string> CommonWords => s_commonWords.Value;

    /// <summary>The suggestions for <paramref name="plainText"/>, best first (full matches, then more words matched, then by name).</summary>
    public static IReadOnlyList<Suggestion> Suggest(string? plainText, IEnumerable<SuggestionCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var inText = Significant(plainText).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (inText.Count == 0)
        {
            return [];
        }

        var found = new List<Suggestion>();
        foreach (var candidate in candidates)
        {
            var words = Significant(candidate.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var matched = words.Count(inText.Contains);
            if (matched > 0)
            {
                found.Add(new Suggestion(candidate.NodeId, candidate.Name, matched, words.Count));
            }
        }

        return [.. found
            .OrderByDescending(s => s.IsFullMatch)
            .ThenByDescending(s => s.MatchedWords)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s => s.NodeId)];
    }

    /// <summary>The words of <paramref name="text"/> worth matching: at least two characters, with a letter or digit, and not common.</summary>
    public static IEnumerable<string> Significant(string? text) =>
        Tokenize(text).Where(w => w.Length >= 2 && !CommonWords.Contains(w));

    /// <summary>
    /// Splits text into lowercase words. A word is letters and digits, with apostrophes inside it kept
    /// ("don't"); a possessive "'s" is cut off ("Kaladin's" is "kaladin"). Everything else separates words.
    /// </summary>
    public static IEnumerable<string> Tokenize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield break;
        }

        var word = new StringBuilder();
        for (var i = 0; i <= text.Length; i++)
        {
            var c = i < text.Length ? text[i] : ' ';
            var isApostrophe = c is '\'' or '’';
            if (char.IsLetterOrDigit(c) || (isApostrophe && word.Length > 0 && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1])))
            {
                word.Append(isApostrophe ? '\'' : char.ToLowerInvariant(c));
                continue;
            }

            if (word.Length > 0)
            {
                var token = word.ToString();
                word.Clear();
                yield return token.EndsWith("'s", StringComparison.Ordinal) ? token[..^2] : token;
            }
        }
    }

    private static HashSet<string> LoadCommonWords()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(CommonWordsResource)
            ?? throw new InvalidOperationException($"The bundled resource {CommonWordsResource} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var word = line.Trim();
            if (word.Length > 0 && word[0] != '#')
            {
                words.Add(word);
            }
        }

        return words;
    }
}
