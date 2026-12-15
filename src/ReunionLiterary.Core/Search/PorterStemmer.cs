namespace ReunionLiterary.Core.Search;

/// <summary>
/// The Porter stemming algorithm (M. F. Porter, 1980) for English, so "walked", "walking" and "walks" are all indexed under "walk".
/// It runs in C# for both providers (A.8): the same words are found on SQLite and on PostgreSQL, and an encrypted universe can build
/// its own index (A.13). It only has to be the same function when indexing and when searching, not match any dictionary.
/// </summary>
public static class PorterStemmer
{
    private static readonly (string Suffix, string Replacement)[] Step2Rules = Sorted(
        ("ational", "ate"), ("tional", "tion"), ("enci", "ence"), ("anci", "ance"), ("izer", "ize"), ("abli", "able"), ("alli", "al"),
        ("entli", "ent"), ("eli", "e"), ("ousli", "ous"), ("ization", "ize"), ("ation", "ate"), ("ator", "ate"), ("alism", "al"),
        ("iveness", "ive"), ("fulness", "ful"), ("ousness", "ous"), ("aliti", "al"), ("iviti", "ive"), ("biliti", "ble"));

    private static readonly (string Suffix, string Replacement)[] Step3Rules = Sorted(
        ("icate", "ic"), ("ative", ""), ("alize", "al"), ("iciti", "ic"), ("ical", "ic"), ("ful", ""), ("ness", ""));

    private static readonly string[] Step4Suffixes =
    [
        "ement", "ance", "ence", "able", "ible", "ment", "ant", "ent", "ion", "ism", "ate", "iti", "ous", "ive", "ize", "al", "er", "ic", "ou",
    ];

    /// <summary>The stem of a lower-case word. Anything that isn't a plain a–z word of at least three letters is returned as it is.</summary>
    public static string Stem(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Length < 3 || !IsPlainWord(word))
        {
            return word;
        }

        var s = Step1A(word);
        s = Step1B(s);
        s = Step1C(s);
        s = Apply(s, Step2Rules, minMeasure: 1);
        s = Apply(s, Step3Rules, minMeasure: 1);
        s = Step4(s);
        return Step5(s);
    }

    private static bool IsPlainWord(string word)
    {
        foreach (var c in word)
        {
            if (c is < 'a' or > 'z')
            {
                return false;
            }
        }

        return true;
    }

    private static (string Suffix, string Replacement)[] Sorted(params (string, string)[] rules) =>
        [.. rules.OrderByDescending(r => r.Item1.Length)];

    private static string Step1A(string s)
    {
        if (s.EndsWith("sses", StringComparison.Ordinal) || s.EndsWith("ies", StringComparison.Ordinal))
        {
            return s[..^2];
        }

        if (s.EndsWith("ss", StringComparison.Ordinal))
        {
            return s;
        }

        return s.EndsWith('s') ? s[..^1] : s;
    }

    private static string Step1B(string s)
    {
        if (s.EndsWith("eed", StringComparison.Ordinal))
        {
            return Measure(s, s.Length - 3) > 0 ? s[..^1] : s;
        }

        string stem;
        if (s.EndsWith("ed", StringComparison.Ordinal) && HasVowel(s, s.Length - 2))
        {
            stem = s[..^2];
        }
        else if (s.EndsWith("ing", StringComparison.Ordinal) && HasVowel(s, s.Length - 3))
        {
            stem = s[..^3];
        }
        else
        {
            return s;
        }

        if (stem.EndsWith("at", StringComparison.Ordinal) || stem.EndsWith("bl", StringComparison.Ordinal) || stem.EndsWith("iz", StringComparison.Ordinal))
        {
            return stem + "e";
        }

        if (EndsInDoubleConsonant(stem) && stem[^1] is not ('l' or 's' or 'z'))
        {
            return stem[..^1];
        }

        return Measure(stem, stem.Length) == 1 && EndsInConsonantVowelConsonant(stem) ? stem + "e" : stem;
    }

    private static string Step1C(string s) =>
        s.EndsWith('y') && HasVowel(s, s.Length - 1) ? s[..^1] + "i" : s;

    /// <summary>The first rule (longest suffix first) whose suffix matches decides; if its stem is too short, nothing changes.</summary>
    private static string Apply(string s, (string Suffix, string Replacement)[] rules, int minMeasure)
    {
        foreach (var (suffix, replacement) in rules)
        {
            if (s.EndsWith(suffix, StringComparison.Ordinal))
            {
                return Measure(s, s.Length - suffix.Length) >= minMeasure ? s[..^suffix.Length] + replacement : s;
            }
        }

        return s;
    }

    private static string Step4(string s)
    {
        foreach (var suffix in Step4Suffixes)
        {
            if (!s.EndsWith(suffix, StringComparison.Ordinal))
            {
                continue;
            }

            var stemLength = s.Length - suffix.Length;
            var allowed = suffix != "ion" || (stemLength > 0 && s[stemLength - 1] is 's' or 't');
            return allowed && Measure(s, stemLength) > 1 ? s[..stemLength] : s;
        }

        return s;
    }

    private static string Step5(string s)
    {
        if (s.EndsWith('e'))
        {
            var measure = Measure(s, s.Length - 1);
            if (measure > 1 || (measure == 1 && !EndsInConsonantVowelConsonant(s[..^1])))
            {
                s = s[..^1];
            }
        }

        return Measure(s, s.Length) > 1 && EndsInDoubleConsonant(s) && s.EndsWith('l') ? s[..^1] : s;
    }

    private static bool IsConsonant(string s, int i) => s[i] switch
    {
        'a' or 'e' or 'i' or 'o' or 'u' => false,
        'y' => i == 0 || !IsConsonant(s, i - 1),
        _ => true,
    };

    /// <summary>Porter's "measure" m of the first <paramref name="length"/> letters: how many vowel-then-consonant runs follow the leading consonants.</summary>
    private static int Measure(string s, int length)
    {
        var n = 0;
        var i = 0;
        while (i < length && IsConsonant(s, i))
        {
            i++;
        }

        while (i < length)
        {
            while (i < length && !IsConsonant(s, i))
            {
                i++;
            }

            if (i >= length)
            {
                break;
            }

            n++;
            while (i < length && IsConsonant(s, i))
            {
                i++;
            }
        }

        return n;
    }

    private static bool HasVowel(string s, int length)
    {
        for (var i = 0; i < length; i++)
        {
            if (!IsConsonant(s, i))
            {
                return true;
            }
        }

        return false;
    }

    private static bool EndsInDoubleConsonant(string s) => s.Length >= 2 && s[^1] == s[^2] && IsConsonant(s, s.Length - 1);

    private static bool EndsInConsonantVowelConsonant(string s) =>
        s.Length >= 3 && IsConsonant(s, s.Length - 3) && !IsConsonant(s, s.Length - 2) && IsConsonant(s, s.Length - 1) && s[^1] is not ('w' or 'x' or 'y');
}
