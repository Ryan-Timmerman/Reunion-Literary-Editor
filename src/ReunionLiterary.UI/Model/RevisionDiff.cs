using System.Net;
using System.Text;
using DiffPlex;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The difference between two versions of a document's text (F-47.3, F-47.4): word counts for the "Changes" bar and
/// the "Change from Previous" text, with added words in <c>&lt;ins&gt;</c> and removed words in <c>&lt;del&gt;</c>.
/// Compared on plain text (paragraph breaks and words), computed on demand for the revision the user selects.
/// </summary>
public sealed class RevisionDiff
{
    private const string Paragraph = "\n";

    private RevisionDiff(int unchanged, int added, int removed, string html)
    {
        Unchanged = unchanged;
        Added = added;
        Removed = removed;
        Html = html;
    }

    /// <summary>Words in both versions.</summary>
    public int Unchanged { get; }

    /// <summary>Words only in the newer version.</summary>
    public int Added { get; }

    /// <summary>Words only in the older version.</summary>
    public int Removed { get; }

    /// <summary>The text with changes marked. Every character of it is HTML-encoded, so it is safe to show as markup; paragraphs are line breaks (show it with <c>white-space: pre-wrap</c>).</summary>
    public string Html { get; }

    /// <summary>Whether the two versions have the same words.</summary>
    public bool IsEmpty => Added == 0 && Removed == 0;

    private int Total => Unchanged + Added + Removed;

    /// <summary>The share of the bar that is unchanged, added, or removed (they add up to 1; all zero for two empty texts).</summary>
    public (double Unchanged, double Added, double Removed) Shares =>
        Total == 0 ? (0, 0, 0) : ((double)Unchanged / Total, (double)Added / Total, (double)Removed / Total);

    /// <summary>Compares the older text (null for none: the first revision, where everything is new) with the newer one.</summary>
    public static RevisionDiff Between(string? previousPlainText, string? plainText)
    {
        var result = new Differ().CreateDiffs(Join(previousPlainText), Join(plainText), ignoreWhiteSpace: false, ignoreCase: false, TokenChunker.Instance);

        var writer = new Writer();
        int unchanged = 0, added = 0, removed = 0;
        var oldIndex = 0;
        var newIndex = 0;
        foreach (var block in result.DiffBlocks)
        {
            unchanged += writer.Emit(result.PiecesNew, ref newIndex, block.InsertStartB, tag: null);
            oldIndex = block.DeleteStartA;
            removed += writer.Emit(result.PiecesOld, ref oldIndex, block.DeleteStartA + block.DeleteCountA, "del");
            added += writer.Emit(result.PiecesNew, ref newIndex, block.InsertStartB + block.InsertCountB, "ins");
        }

        unchanged += writer.Emit(result.PiecesNew, ref newIndex, result.PiecesNew.Count, tag: null);
        return new RevisionDiff(unchanged, added, removed, writer.ToString());
    }

    /// <summary>
    /// <see cref="Between"/> on a worker thread. The comparison takes time that grows with the square of the text when
    /// the two versions hardly match (seconds, for a whole novel replaced), and a page awaiting it would stay frozen.
    /// </summary>
    public static Task<RevisionDiff> BetweenAsync(string? previousPlainText, string? plainText) =>
        Task.Run(() => Between(previousPlainText, plainText));

    /// <summary>The text as NUL-separated tokens: words and paragraph breaks. (A word can't hold a NUL: whitespace splits words and NULs are removed first.)</summary>
    private static string Join(string? plainText)
    {
        var tokens = new List<string>();
        foreach (var line in (plainText ?? "").Replace("\0", "", StringComparison.Ordinal).ReplaceLineEndings("\n").Split('\n'))
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
            {
                continue;
            }

            if (tokens.Count > 0)
            {
                tokens.Add(Paragraph);
            }

            tokens.AddRange(words);
        }

        return string.Join('\0', tokens);
    }

    private sealed class TokenChunker : IChunker
    {
        public static TokenChunker Instance { get; } = new();

        public IReadOnlyList<string> Chunk(string str) => str.Length == 0 ? [] : str.Split((char)0);
    }

    /// <summary>Writes tokens as encoded words separated by spaces, runs of changed ones inside a tag, paragraph breaks as line breaks.</summary>
    private sealed class Writer
    {
        private readonly StringBuilder _html = new();
        private bool _needSpace;

        /// <summary>Writes pieces from <paramref name="from"/> up to <paramref name="to"/>; returns how many were words.</summary>
        public int Emit(IReadOnlyList<string> pieces, ref int from, int to, string? tag)
        {
            var words = 0;
            var open = false;
            for (; from < to; from++)
            {
                if (pieces[from] == Paragraph)
                {
                    Close(ref open, tag);
                    _html.Append('\n');
                    _needSpace = false;
                    continue;
                }

                if (_needSpace && !open)
                {
                    _html.Append(' ');
                    _needSpace = false;
                }

                if (tag is not null && !open)
                {
                    _html.Append('<').Append(tag).Append('>');
                    open = true;
                }
                else if (_needSpace)
                {
                    _html.Append(' ');
                }

                _html.Append(WebUtility.HtmlEncode(pieces[from]));
                _needSpace = true;
                words++;
            }

            Close(ref open, tag);
            return words;
        }

        public override string ToString() => _html.ToString();

        private void Close(ref bool open, string? tag)
        {
            if (open)
            {
                _html.Append("</").Append(tag).Append('>');
                open = false;
            }
        }
    }
}
