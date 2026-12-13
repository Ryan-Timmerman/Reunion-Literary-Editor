using System.Text;

namespace ReunionLiterary.Core.Text;

/// <summary>
/// The one word-count algorithm (R-13), used for the live count in the editor, the
/// <c>WordCount</c> stored on every revision and autosave, and all statistics.
/// </summary>
/// <remarks>
/// Rules:
/// <list type="bullet">
/// <item>Text is split on whitespace (any Unicode whitespace, including non-breaking spaces and line breaks).</item>
/// <item>A piece counts as one word if it contains a letter or a digit, so <c>“Hello,</c>, <c>1984</c> and
/// <c>don’t</c> are words, while <c>—</c>, <c>*</c> and <c>…</c> on their own are not.</item>
/// <item>Chinese and Japanese characters (Han, Hiragana, Katakana) count one word each, since those
/// languages don't separate words with spaces; letters and digits around them count as separate words.</item>
/// </list>
/// TRWEdit3's statistics counted differently: they split only on the space character and counted pieces
/// starting with a letter, so they missed words after a line break or starting with a quote mark or a digit.
/// </remarks>
public static class WordCounter
{
    /// <summary>The number of words in plain text.</summary>
    public static int Count(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return 0;
        }

        var count = 0;
        var inWord = false;          // inside a run of non-whitespace, non-CJK characters
        var wordHasLetter = false;   // that run contains a letter or digit

        foreach (var rune in plainText.EnumerateRunes())
        {
            if (Rune.IsWhiteSpace(rune) || IsCjk(rune))
            {
                if (inWord && wordHasLetter)
                {
                    count++;
                }

                inWord = false;
                wordHasLetter = false;
                if (IsCjk(rune))
                {
                    count++;
                }

                continue;
            }

            inWord = true;
            wordHasLetter |= Rune.IsLetterOrDigit(rune);
        }

        if (inWord && wordHasLetter)
        {
            count++;
        }

        return count;
    }

    /// <summary>The number of words in document HTML: <see cref="Count"/> of <see cref="HtmlText.ToPlainText"/>.</summary>
    public static int CountHtml(string? html) => Count(HtmlText.ToPlainText(html));

    private static bool IsCjk(Rune rune) => rune.Value switch
    {
        >= 0x3040 and <= 0x30FF => true,   // Hiragana, Katakana
        >= 0x3400 and <= 0x4DBF => true,   // CJK Extension A
        >= 0x4E00 and <= 0x9FFF => true,   // CJK Unified Ideographs
        >= 0xF900 and <= 0xFAFF => true,   // CJK Compatibility Ideographs
        >= 0x20000 and <= 0x3134F => true, // CJK Extensions B–G
        _ => false,
    };
}
