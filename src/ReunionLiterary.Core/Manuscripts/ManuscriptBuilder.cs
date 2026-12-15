using System.Globalization;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Manuscripts;

/// <summary>
/// Builds a <see cref="Manuscript"/> from the nodes under a manuscript root (F-17.1, F-17.3), reading the structure's manuscript
/// roles, never names (A.12): a <see cref="ManuscriptRole.Chapter"/> starts a new page headed "Chapter N", a
/// <see cref="ManuscriptRole.Section"/> starts a section (separated from the one before by "#"), and a
/// <see cref="ManuscriptRole.Text"/> node contributes its document. Everything else only holds the rest. A chapter with no text is
/// left out and takes no number, and text outside any chapter gets its own page without a heading.
/// </summary>
public static class ManuscriptBuilder
{
    private static readonly HtmlParser s_parser = new();

    private static readonly HashSet<string> s_blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "li", "pre",
    };

    /// <summary>
    /// The manuscript under <paramref name="rootId"/>. <paramref name="nodes"/> must list the root's descendants in reading order
    /// (children in sibling order, depth first), which is how the data layer returns a subtree. The root itself need not be among them.
    /// </summary>
    public static Manuscript Build(Guid rootId, string title, string author, IReadOnlyList<ManuscriptSource> nodes)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(author);
        ArgumentNullException.ThrowIfNull(nodes);

        var chapterOf = new Dictionary<Guid, Guid?> { [rootId] = null }; // every node inside the manuscript, with the chapter it is in
        var chapters = new List<ManuscriptChapter>();
        var sections = new List<ManuscriptSection>();
        var current = (Id: (Guid?)null, Name: "");
        var open = new List<ManuscriptParagraph>();
        var hasSection = false;
        var words = 0;
        var number = 0;

        void CloseSection()
        {
            if (hasSection && open.Count > 0)
            {
                sections.Add(new ManuscriptSection(open));
            }

            open = [];
            hasSection = false;
        }

        void CloseChapter()
        {
            CloseSection();
            if (sections.Count > 0)
            {
                chapters.Add(new ManuscriptChapter(current.Id is null ? (int?)null : ++number, current.Name, sections));
            }

            sections = [];
        }

        foreach (var node in nodes)
        {
            if (node.ParentId is not { } parent || !chapterOf.TryGetValue(parent, out var chapter))
            {
                continue;
            }

            chapterOf[node.Id] = node.Role == ManuscriptRole.Chapter ? node.Id : chapter;
            if (node.Role is ManuscriptRole.Section or ManuscriptRole.Text && chapter != current.Id)
            {
                // The walk has left the chapter: what follows isn't part of it.
                CloseChapter();
                current = (null, "");
            }

            switch (node.Role)
            {
                case ManuscriptRole.Chapter:
                    CloseChapter();
                    current = (node.Id, node.Name);
                    break;
                case ManuscriptRole.Section:
                    CloseSection();
                    hasSection = true;
                    break;
                case ManuscriptRole.Text:
                    if (!hasSection)
                    {
                        // Text with no section of its own (a chapter's text directly): one section.
                        hasSection = true;
                    }

                    open.AddRange(Paragraphs(node.Html));
                    words += node.Words;
                    break;
            }
        }

        CloseChapter();
        return new Manuscript(title, author, words, chapters);
    }

    /// <summary>The paragraphs of a document's HTML with the manuscript formatting applied; empty paragraphs are dropped.</summary>
    public static IReadOnlyList<ManuscriptParagraph> Paragraphs(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var body = s_parser.ParseDocument(html).Body;
        var result = new List<ManuscriptParagraph>();
        var runs = new List<ManuscriptRun>();

        void End()
        {
            var paragraph = Finish(runs);
            if (paragraph is not null)
            {
                result.Add(paragraph);
            }

            runs = [];
        }

        void Walk(INode node, bool bold, bool italic, bool underline)
        {
            switch (node)
            {
                case IText text:
                    runs.Add(new ManuscriptRun(text.Data, bold, italic, underline));
                    break;
                case IElement element:
                    var name = element.LocalName;
                    if (name is "script" or "style" or "template")
                    {
                        return;
                    }

                    if (name == "br")
                    {
                        End();
                        return;
                    }

                    var block = s_blocks.Contains(name);
                    if (block)
                    {
                        End();
                    }

                    // A style wins over the tag, as in a browser: Google Docs wraps what it copies in <b style="font-weight:normal">.
                    var style = element.GetAttribute("style");
                    var b = StyledBold(style) ?? (bold || name is "b" or "strong");
                    var i = StyledItalic(style) ?? (italic || name is "i" or "em");
                    var u = underline || (StyledUnderline(style) ?? name == "u");
                    foreach (var child in element.ChildNodes)
                    {
                        Walk(child, b, i, u);
                    }

                    if (block)
                    {
                        End();
                    }

                    break;
            }
        }

        if (body is not null)
        {
            foreach (var child in body.ChildNodes)
            {
                Walk(child, false, false, false);
            }
        }

        End();
        return result;
    }

    private static bool? StyledBold(string? style) => StyleValue(style, "font-weight") switch
    {
        "bold" or "bolder" => true,
        "normal" or "lighter" => false,
        { } value when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var weight) => weight >= 600,
        _ => null,
    };

    private static bool? StyledItalic(string? style) => StyleValue(style, "font-style") switch
    {
        "normal" => false,
        { } value when value == "italic" || value.StartsWith("oblique", StringComparison.Ordinal) => true,
        _ => null,
    };

    private static bool? StyledUnderline(string? style) =>
        (StyleValue(style, "text-decoration-line") ?? StyleValue(style, "text-decoration"))?.Contains("underline", StringComparison.Ordinal);

    /// <summary>A property's value in an inline style, in lower case; the last one counts. Null if it isn't there.</summary>
    private static string? StyleValue(string? style, string property)
    {
        string? found = null;
        foreach (var declaration in (style ?? "").Split(';'))
        {
            var colon = declaration.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && declaration.AsSpan(0, colon).Trim().Equals(property, StringComparison.OrdinalIgnoreCase))
            {
                found = declaration[(colon + 1)..].Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
            }
        }

        return found;
    }

    /// <summary>Formats a paragraph's runs (quotes judged across run boundaries) and drops it if nothing is left.</summary>
    private static ManuscriptParagraph? Finish(List<ManuscriptRun> runs)
    {
        var formatted = new List<ManuscriptRun>(runs.Count);
        char? previous = null;
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            char? after = runs.Skip(i + 1).SelectMany(r => r.Text).Where(c => !ManuscriptTypography.IsQuote(c)).Select(c => (char?)c).FirstOrDefault();

            // Line breaks inside a text node are white space in HTML.
            var text = ManuscriptTypography.Format(run.Text.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '), previous, after);
            if (previous is null)
            {
                text = text.TrimStart();
            }

            if (text.Length == 0)
            {
                continue;
            }

            formatted.Add(run with { Text = text });
            previous = text[^1];
        }

        if (formatted.Count == 0)
        {
            return null;
        }

        formatted[^1] = formatted[^1] with { Text = formatted[^1].Text.TrimEnd() };
        return formatted.Sum(r => r.Text.Length) == 0 ? null : new ManuscriptParagraph(formatted);
    }
}
