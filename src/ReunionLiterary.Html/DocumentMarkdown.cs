using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Markdig;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Html;

/// <summary>
/// Markdown for agents (W-14.5): documents are stored as HTML, and agents read and write Markdown by default. Markdown goes in through
/// Markdig and then, like any save, through <see cref="DocumentHtmlCleaner"/>; HTML comes out through <see cref="FromHtml"/>, which
/// escapes text that would otherwise read as Markdown syntax, so a document read and saved back is unchanged. Raw HTML inside Markdown is
/// text, except the few inline tags Markdown has no syntax for (<c>&lt;sub&gt;</c>, <c>&lt;sup&gt;</c>, <c>&lt;u&gt;</c>, <c>&lt;br&gt;</c>).
/// Formatting Markdown can't carry (alignment, colours, fonts, merged cells...) is lost on the way out; <see cref="RoundTrips"/> says
/// whether a document has any, and the agent tools then refuse a Markdown save.
/// </summary>
public static partial class DocumentMarkdown
{
    private static readonly MarkdownPipeline Pipeline = BuildPipeline();
    private static readonly HtmlParser Parser = new();

    private static readonly HashSet<string> s_blocks = new(StringComparer.Ordinal)
    {
        "address", "article", "aside", "blockquote", "dd", "details", "div", "dl", "dt", "figcaption", "figure", "footer", "h1", "h2", "h3",
        "h4", "h5", "h6", "header", "hr", "li", "main", "nav", "ol", "p", "pre", "section", "summary", "table", "ul",
    };

    private static MarkdownPipeline BuildPipeline()
    {
        // Strikethrough (~~x~~) only: the other extras (~sub~, ^sup^, ++ins++, ==mark==) would turn ordinary text into formatting.
        // HTML blocks are off (a line starting with a tag is text); inline HTML is parsed so the allowed tags can be kept (ToHtml).
        var builder = new MarkdownPipelineBuilder().UseEmphasisExtras(Markdig.Extensions.EmphasisExtras.EmphasisExtraOptions.Strikethrough).UsePipeTables();
        builder.BlockParsers.RemoveAll(p => p is HtmlBlockParser);
        return builder.Build();
    }

    /// <summary>Markdown to HTML. The caller still cleans it (the save does).</summary>
    public static string ToHtml(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var html in document.Descendants<HtmlInline>().ToList())
        {
            if (!AllowedInlineHtml().IsMatch(html.Tag))
            {
                html.ReplaceBy(new LiteralInline(html.Tag));
            }
        }

        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.Render(document);
        writer.Flush();
        return writer.ToString().Trim();
    }

    /// <summary>A document's HTML as Markdown. Elements Markdown can't express keep their text.</summary>
    public static string FromHtml(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var body = Parser.ParseDocument(html).Body;
        return body is null ? "" : Blocks(body.ChildNodes, "\n\n").Trim();
    }

    /// <summary>Child nodes as Markdown blocks; runs of inline nodes between blocks make a paragraph.</summary>
    private static string Blocks(IEnumerable<INode> nodes, string separator)
    {
        var parts = new List<string>();
        var inline = new List<INode>();
        string? previousList = null;

        void Flush()
        {
            var text = InlineGroup(inline);
            inline.Clear();
            if (text.Length > 0)
            {
                parts.Add(text);
                previousList = null;
            }
        }

        foreach (var node in nodes)
        {
            if (node is IElement element && s_blocks.Contains(element.LocalName))
            {
                Flush();
                var block = Block(element, ref previousList);
                if (block.Length > 0)
                {
                    parts.Add(block);
                }
            }
            else if (node is IText or IElement)
            {
                inline.Add(node);
            }
        }

        Flush();
        return string.Join(separator, parts);
    }

    /// <summary>Inline nodes as one paragraph's Markdown, escaped so it can't start a block.</summary>
    private static string InlineGroup(IEnumerable<INode> nodes) => EscapeLineStart(Inline(nodes).Trim(' '));

    private static string Block(IElement element, ref string? previousList)
    {
        var list = previousList;
        previousList = null;
        switch (element.LocalName)
        {
            case "p":
                return InlineGroup(element.ChildNodes);
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                var heading = Inline(element.ChildNodes).Trim(' ');

                // A heading's trailing #s are a closing sequence; an escaped last # keeps them text.
                if (heading.EndsWith('#'))
                {
                    heading = heading[..^1] + "\\#";
                }

                return new string('#', element.LocalName[1] - '0') + (heading.Length > 0 ? " " + heading : "");
            case "blockquote":
                return string.Join('\n', Blocks(element.ChildNodes, "\n\n").Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l));
            case "ul" or "ol":
                var (markdown, marker) = List(element, list);
                previousList = marker;
                return markdown;
            case "pre":
                return CodeBlock(element);
            case "hr":
                return "---";
            case "table":
                return Table(element);
            default:
                return Blocks(element.ChildNodes, "\n\n");
        }
    }

    /// <summary>A list. Two lists in a row use different markers, or Markdown would join them into one.</summary>
    private static (string Markdown, string Marker) List(IElement list, string? previousMarker)
    {
        var ordered = list.LocalName == "ol";
        var marker = ordered
            ? (previousMarker == "." ? ")" : ".")
            : (previousMarker == "-" ? "*" : "-");
        var start = ordered && int.TryParse(list.GetAttribute("start"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : 1;
        var items = list.Children.Where(c => c.LocalName == "li").ToList();

        // A list whose items hold paragraphs is "loose" in Markdown: blank lines between items and blocks.
        var loose = items.Any(i => i.Children.Any(c => c.LocalName == "p"));
        var rendered = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            var prefix = ordered ? (start + i).ToString(CultureInfo.InvariantCulture) + marker : marker;
            var indent = new string(' ', prefix.Length + 1);
            var content = Blocks(items[i].ChildNodes, loose ? "\n\n" : "\n");
            var lines = content.Split('\n');
            rendered.Add(string.Join('\n', lines.Select((l, n) => n == 0 ? (l.Length == 0 ? prefix : prefix + " " + l) : (l.Length == 0 ? "" : indent + l))));
        }

        return (string.Join(loose ? "\n\n" : "\n", rendered), marker);
    }

    private static string CodeBlock(IElement pre)
    {
        var text = new StringBuilder();
        AppendCodeText(pre, text);
        var code = text.ToString();
        if (code.EndsWith('\n'))
        {
            code = code[..^1];
        }

        var fence = new string('`', Math.Max(3, LongestRun(code, '`') + 1));
        return code.Length == 0 ? fence + "\n" + fence : fence + "\n" + code + "\n" + fence;
    }

    private static void AppendCodeText(INode node, StringBuilder text)
    {
        foreach (var child in node.ChildNodes)
        {
            switch (child)
            {
                case IText t:
                    text.Append(t.Data);
                    break;
                case IElement { LocalName: "br" }:
                    text.Append('\n');
                    break;
                case IElement e:
                    AppendCodeText(e, text);
                    break;
            }
        }
    }

    /// <summary>A pipe table; its first row is the header (Markdown tables always have one).</summary>
    private static string Table(IElement table)
    {
        var rows = table.QuerySelectorAll("tr").Where(r => r.Closest("table") == table).ToList();
        if (rows.Count == 0)
        {
            return "";
        }

        var cells = rows.Select(r => r.Children.Where(c => c.LocalName is "td" or "th").Select(c => Inline(c.ChildNodes).Trim(' ')).ToList()).ToList();
        var width = Math.Max(1, cells.Max(r => r.Count));
        string Row(List<string> row) => "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => i < row.Count ? row[i] : "")) + " |";
        var lines = new List<string> { Row(cells[0]), "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => ColumnDelimiter(rows, i))) + " |" };
        lines.AddRange(cells.Skip(1).Select(Row));
        return string.Join('\n', lines);
    }

    /// <summary>A column's "---", with colons when every cell in it is aligned the same way, which is all Markdown can say.</summary>
    private static string ColumnDelimiter(List<IElement> rows, int column)
    {
        var alignments = rows
            .Select(r => r.Children.Where(c => c.LocalName is "td" or "th").ElementAtOrDefault(column))
            .OfType<IElement>()
            .Select(c => TextAlign().Match(c.GetAttribute("style") ?? "").Groups[1].Value.ToLowerInvariant())
            .Distinct()
            .ToList();
        return alignments is [var only] ? only switch { "left" => ":---", "center" => ":---:", "right" => "---:", _ => "---" } : "---";
    }

    private static string Inline(IEnumerable<INode> nodes)
    {
        var markdown = new StringBuilder();
        foreach (var node in nodes)
        {
            switch (node)
            {
                case IText text:
                    markdown.Append(Escape(HtmlWhitespace().Replace(text.Data, " ")));
                    break;
                case IElement element:
                    AppendInline(element, markdown);
                    break;
            }
        }

        return markdown.ToString();
    }

    private static void AppendInline(IElement element, StringBuilder markdown)
    {
        switch (element.LocalName)
        {
            case "strong" or "b":
                markdown.Append(Wrap(Inline(element.ChildNodes), "**", "__"));
                break;
            case "em" or "i":
                markdown.Append(Wrap(Inline(element.ChildNodes), "*", "_"));
                break;
            case "del" or "s" or "strike":
                markdown.Append(Wrap(Inline(element.ChildNodes), "~~", "~~"));
                break;
            case "u" or "sub" or "sup":
                markdown.Append('<').Append(element.LocalName).Append('>').Append(Inline(element.ChildNodes)).Append("</").Append(element.LocalName).Append('>');
                break;
            case "br":
                markdown.Append("<br>");
                break;
            case "code":
                markdown.Append(CodeSpan(element.TextContent));
                break;
            case "a" when element.GetAttribute("href") is { } href:
                // "!" right before "[" would make the link an image.
                if (markdown.Length > 0 && markdown[^1] == '!')
                {
                    markdown.Insert(markdown.Length - 1, '\\');
                }

                markdown.Append('[').Append(Inline(element.ChildNodes)).Append("](").Append(Destination(href)).Append(Title(element)).Append(')');
                break;
            case "img" when element.GetAttribute("src") is { } src:
                markdown.Append("![").Append(Escape(element.GetAttribute("alt") ?? "")).Append("](").Append(Destination(src)).Append(Title(element)).Append(')');
                break;
            default:
                markdown.Append(Inline(element.ChildNodes));
                break;
        }
    }

    /// <summary>
    /// Emphasis around text. Spaces go outside the delimiters (Markdown ignores "** bold**"), and the other delimiter is used when the
    /// text already starts or ends with the first one's character, so "***" never has to be read as one or the other.
    /// </summary>
    private static string Wrap(string inner, string delimiter, string alternative)
    {
        var core = inner.Trim(' ');
        if (core.Length == 0)
        {
            return inner;
        }

        var lead = inner[..(inner.Length - inner.TrimStart(' ').Length)];
        var trail = inner[inner.TrimEnd(' ').Length..];
        var use = core[0] == delimiter[0] || core[^1] == delimiter[0] ? alternative : delimiter;
        return lead + use + core + use + trail;
    }

    private static string CodeSpan(string text)
    {
        var code = HtmlWhitespace().Replace(text, " ");
        if (code.Length == 0)
        {
            return "";
        }

        var fence = new string('`', LongestRun(code, '`') + 1);
        var pad = code[0] == '`' || code[^1] == '`' || (code[0] == ' ' && code[^1] == ' ' && code.Trim(' ').Length > 0) ? " " : "";
        return fence + pad + code + pad + fence;
    }

    private static string Destination(string url) =>
        url.Length == 0 || url.Any(c => c is ' ' or '(' or ')' or '<' or '>' or '\\' || char.IsControl(c))
            ? "<" + url.Replace("<", "%3C", StringComparison.Ordinal).Replace(">", "%3E", StringComparison.Ordinal).Replace("\\", "%5C", StringComparison.Ordinal) + ">"
            : url;

    private static string Title(IElement element) =>
        element.GetAttribute("title") is { Length: > 0 } title
            ? " \"" + title.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\""
            : "";

    /// <summary>
    /// Text with every character that could start inline Markdown escaped. "&amp;" is escaped only before what reads as an entity, and a
    /// non-breaking space is written as "&amp;nbsp;" so an agent can see it.
    /// </summary>
    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length + 8);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            switch (c)
            {
                case '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '~' or '|':
                    escaped.Append('\\').Append(c);
                    break;
                case '&' when EntityStart().IsMatch(text.AsSpan(i)):
                    escaped.Append("\\&");
                    break;
                case '\u00A0':
                    escaped.Append("&nbsp;");
                    break;
                default:
                    escaped.Append(c);
                    break;
            }
        }

        return escaped.ToString();
    }

    /// <summary>Escapes what would make a paragraph's first line a heading, quote, list item, rule or setext underline.</summary>
    private static string EscapeLineStart(string line)
    {
        if (line.Length == 0)
        {
            return line;
        }

        if (line[0] is '#' or '>' or '-' or '+' or '=')
        {
            return "\\" + line;
        }

        var ordered = OrderedListStart().Match(line);
        return ordered.Success ? line[..ordered.Groups[2].Index] + "\\" + line[ordered.Groups[2].Index..] : line;
    }

    private static int LongestRun(string text, char c)
    {
        int longest = 0, run = 0;
        foreach (var ch in text)
        {
            run = ch == c ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        return longest;
    }

    /// <summary>
    /// Whether a document survives being read as Markdown and saved back unchanged: when it doesn't, saving it as Markdown would drop
    /// formatting the person made (alignment, colours, fonts...), so an agent must save it as HTML (W-14.5).
    /// </summary>
    public static bool RoundTrips(string html, IHtmlCleaner cleaner)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(cleaner);
        var stored = cleaner.Clean(html);
        return string.Equals(Canonical(stored), Canonical(cleaner.Clean(ToHtml(FromHtml(stored)))), StringComparison.Ordinal);
    }

    /// <summary>
    /// Cleaned HTML in a form where two documents that look the same compare equal: the same tag names for the same formatting, attributes
    /// in order, and whitespace that never shows collapsed.
    /// </summary>
    public static string Canonical(string cleanHtml)
    {
        ArgumentNullException.ThrowIfNull(cleanHtml);
        var body = Parser.ParseDocument(cleanHtml).Body;
        if (body is null)
        {
            return "";
        }

        foreach (var element in body.QuerySelectorAll("*").ToList())
        {
            var name = element.LocalName switch
            {
                "b" => "strong",
                "i" => "em",
                "s" or "strike" => "del",
                _ => null,
            };
            var current = name is null ? element : Rename(element, name);
            switch (current.LocalName)
            {
                case "ol" when current.GetAttribute("start") == "1":
                    current.RemoveAttribute("start");
                    break;
                case "img" when current.GetAttribute("alt") == "":
                    current.RemoveAttribute("alt");
                    break;
                case "pre":
                    if (current.Children.Length == 1 && current.FirstElementChild is { LocalName: "code", Attributes.Length: 0 } code
                        && current.ChildNodes.All(n => n == code || n is IText { Data.Length: 0 }))
                    {
                        current.InnerHtml = code.InnerHtml;
                    }

                    if (current.LastChild is IText last && last.Data.EndsWith('\n'))
                    {
                        last.Data = last.Data[..^1];
                    }

                    break;
            }

            SortAttributes(current);
        }

        var parts = PreBlock().Split(body.InnerHtml);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].StartsWith("<pre", StringComparison.Ordinal))
            {
                continue;
            }

            var text = Whitespace().Replace(parts[i], " ");
            string previous;
            do
            {
                previous = text;
                text = Whitespace().Replace(SpaceAfterOpen().Replace(SpaceBeforeClose().Replace(text, "</$1> "), " <$1$2>"), " ");
            }
            while (!string.Equals(previous, text, StringComparison.Ordinal));

            parts[i] = BlockBoundary().Replace(text, "$1");
        }

        return string.Concat(parts).Trim();
    }

    private static IElement Rename(IElement element, string name)
    {
        var renamed = element.Owner!.CreateElement(name);
        foreach (var attribute in element.Attributes)
        {
            renamed.SetAttribute(attribute.Name, attribute.Value);
        }

        while (element.FirstChild is { } child)
        {
            renamed.AppendChild(child);
        }

        element.Replace(renamed);
        return renamed;
    }

    private static void SortAttributes(IElement element)
    {
        if (element.Attributes.Length < 2)
        {
            return;
        }

        var attributes = element.Attributes.Select(a => (a.Name, a.Value)).OrderBy(a => a.Name, StringComparer.Ordinal).ToList();
        foreach (var (name, _) in attributes)
        {
            element.RemoveAttribute(name);
        }

        foreach (var (name, value) in attributes)
        {
            element.SetAttribute(name, value);
        }
    }

    /// <summary>The inline tags Markdown may carry: what the editor makes that Markdown has no syntax for.</summary>
    [GeneratedRegex(@"^<(?:/?(?:sub|sup|u)|br\s*/?)>$", RegexOptions.IgnoreCase)]
    private static partial Regex AllowedInlineHtml();

    [GeneratedRegex(@"text-align\s*:\s*(left|center|right)", RegexOptions.IgnoreCase)]
    private static partial Regex TextAlign();

    /// <summary>HTML's whitespace (not a non-breaking space, which shows).</summary>
    [GeneratedRegex(@"[ \t\r\n\f]+")]
    private static partial Regex HtmlWhitespace();

    [GeneratedRegex(@"^&(?:#[0-9]+|#[xX][0-9a-fA-F]+|[A-Za-z][A-Za-z0-9]*);")]
    private static partial Regex EntityStart();

    [GeneratedRegex(@"^([0-9]+)([.)])")]
    private static partial Regex OrderedListStart();

    [GeneratedRegex(@"(<pre\b[\s\S]*?</pre>)")]
    private static partial Regex PreBlock();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"<(strong|em|del|u|sub|sup|a)((?:\s[^>]*)?)> ")]
    private static partial Regex SpaceAfterOpen();

    [GeneratedRegex(@" </(strong|em|del|u|sub|sup|a)>")]
    private static partial Regex SpaceBeforeClose();

    [GeneratedRegex(@"\s*(</?(?:p|li|ul|ol|h[1-6]|blockquote|table|thead|tbody|tfoot|tr|td|th|pre|hr|div|br)\b[^>]*>)\s*")]
    private static partial Regex BlockBoundary();
}
