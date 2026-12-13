using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace ReunionLiterary.Core.Text;

/// <summary>
/// Plain text from document HTML (A.2 <c>PlainText</c>, used for search, word counts and previews).
/// Block elements and line breaks become line breaks, so words in adjacent paragraphs never run
/// together; entities are decoded; script and style content is dropped.
/// </summary>
public static class HtmlText
{
    private static readonly HtmlParser s_parser = new();

    private static readonly HashSet<string> s_blockElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "dd", "div", "dl", "dt", "figcaption", "figure",
        "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p",
        "pre", "section", "table", "tbody", "td", "tfoot", "th", "thead", "tr", "ul",
    };

    private static readonly HashSet<string> s_skippedElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "template", "noscript",
    };

    /// <summary>
    /// The text of <paramref name="html"/>: one line per block, runs of spaces collapsed,
    /// no leading or trailing blank lines.
    /// </summary>
    public static string ToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }

        var document = s_parser.ParseDocument(html);
        var raw = new StringBuilder(html.Length);
        Append(document.Body ?? (INode)document, raw, preformatted: false);
        return Normalize(raw);
    }

    // In HTML a line break in the source is just a space, except inside <pre>.
    private static void Append(INode node, StringBuilder text, bool preformatted)
    {
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText t when preformatted:
                    text.Append(t.Data.ReplaceLineEndings("\n"));
                    break;

                case IText t:
                    text.Append(t.Data.Replace('\r', ' ').Replace('\n', ' '));
                    break;

                case IElement e when s_skippedElements.Contains(e.LocalName):
                    break;

                case IElement e when e.LocalName.Equals("br", StringComparison.OrdinalIgnoreCase):
                    text.Append('\n');
                    break;

                case IElement e when s_blockElements.Contains(e.LocalName):
                    text.Append('\n');
                    Append(e, text, preformatted || e.LocalName.Equals("pre", StringComparison.OrdinalIgnoreCase));
                    text.Append('\n');
                    break;

                case IElement e:
                    Append(e, text, preformatted);
                    break;
            }
        }
    }

    // Collapse whitespace within lines, trim each line, and drop blank lines.
    private static string Normalize(StringBuilder raw)
    {
        var result = new StringBuilder(raw.Length);
        foreach (var line in raw.ToString().Split('\n'))
        {
            var pendingSpace = false;
            var lineStart = result.Length;
            foreach (var c in line)
            {
                if (char.IsWhiteSpace(c))
                {
                    pendingSpace = result.Length > lineStart;
                    continue;
                }

                if (pendingSpace)
                {
                    result.Append(' ');
                    pendingSpace = false;
                }

                result.Append(c);
            }

            if (result.Length > lineStart)
            {
                result.Append('\n');
            }
        }

        if (result.Length > 0)
        {
            result.Length--; // final '\n'
        }

        return result.ToString();
    }
}
