using System.Globalization;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// The known universe settings (A.9) and the type of each value. Values are stored as
/// invariant-culture strings. Unknown keys are allowed for now (A.9 leaves that open), and their
/// values aren't checked.
/// </summary>
public static class UniverseSettingKeys
{
    public const string IsProtected = "IsProtected";
    public const string ManuscriptAuthorName = "ManuscriptAuthorName";
    public const string WordsPerPage = "WordsPerPage";
    public const string WordsPerMinute = "WordsPerMinute";
    public const string TypicalBookLength = "TypicalBookLength";
    public const string SearchLanguage = "SearchLanguage";

    /// <summary>Search languages both providers support (A.8). English only, until per-universe languages are built.</summary>
    public static IReadOnlyList<string> SearchLanguages { get; } = ["english"];

    /// <summary>Whether <paramref name="value"/> is valid for <paramref name="key"/>; if not, a message without the value (A.13 rule 8).</summary>
    public static bool TryValidate(string key, string value, out string? error)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        error = key switch
        {
            IsProtected when value is not ("true" or "false") => $"{key} must be true or false.",
            WordsPerPage or WordsPerMinute or TypicalBookLength when !IsPositiveInteger(value) => $"{key} must be a whole number above zero.",
            SearchLanguage when !SearchLanguages.Contains(value, StringComparer.Ordinal) =>
                $"{key} must be one of: {string.Join(", ", SearchLanguages)}.",
            _ => null,
        };
        return error is null;
    }

    private static bool IsPositiveInteger(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0;
}
