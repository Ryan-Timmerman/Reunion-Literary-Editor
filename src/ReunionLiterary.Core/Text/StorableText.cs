using System.Text;

namespace ReunionLiterary.Core.Text;

/// <summary>
/// What a database can hold as text (A.4): anything but NUL, which PostgreSQL refuses, and half of a surrogate pair, which isn't a
/// character and has no UTF-8 form. Both are invisible and usually arrive by pasting. SQLite would take some of it, but the same rule
/// applies there, so a universe can always move to a server.
/// </summary>
public static class StorableText
{
    /// <summary>Whether <paramref name="text"/> can be stored as it is.</summary>
    public static bool IsStorable(string? text)
    {
        for (var i = 0; i < (text?.Length ?? 0); i++)
        {
            var c = text![i];
            if (c == '\0')
            {
                return false;
            }

            if (char.IsSurrogate(c))
            {
                if (i + 1 >= text.Length || !char.IsSurrogatePair(c, text[i + 1]))
                {
                    return false;
                }

                i++;
            }
        }

        return true;
    }

    /// <summary>The text without what can't be stored, for where refusing would lose someone's work (documents, imports).</summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (IsStorable(text))
        {
            return text;
        }

        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (i + 1 < text.Length && char.IsSurrogatePair(c, text[i + 1]))
            {
                clean.Append(c).Append(text[++i]);
            }
            else if (c != '\0' && !char.IsSurrogate(c))
            {
                clean.Append(c);
            }
        }

        return clean.ToString();
    }
}
