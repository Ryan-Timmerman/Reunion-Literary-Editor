using System.Net;
using System.Text;

namespace ReunionLiterary.Core.Manuscripts;

/// <summary>A manuscript as plain text (F-46.1, F-46.2) or as styled HTML for the clipboard (F-17.5, F-46.4).</summary>
public static class ManuscriptRenderer
{
    /// <summary>The marker between the sections of a chapter (F-17.3).</summary>
    public const char SectionSeparator = '#';

    /// <summary>The heading of a chapter (F-17.3); null for text outside any chapter.</summary>
    public static string? ChapterHeading(ManuscriptChapter chapter) => chapter.Number is { } n ? $"Chapter {n}" : null;

    /// <summary>The title page lines: the title, the author, and the rounded word count (F-17.2).</summary>
    public static IReadOnlyList<string> TitleLines(Manuscript manuscript)
    {
        var lines = new List<string> { manuscript.Title };
        if (manuscript.Author.Length > 0)
        {
            lines.Add($"by {manuscript.Author}");
        }

        lines.Add($"about {manuscript.ApproximateWords} words");
        return lines;
    }

    /// <summary>Plain text: the title page, then each chapter under its heading, one paragraph per line with a blank line between.</summary>
    public static string ToPlainText(Manuscript manuscript)
    {
        ArgumentNullException.ThrowIfNull(manuscript);
        var text = new StringBuilder();
        text.AppendJoin('\n', TitleLines(manuscript)).Append("\n\n");
        foreach (var chapter in manuscript.Chapters)
        {
            if (ChapterHeading(chapter) is { } heading)
            {
                text.Append('\n').Append(heading).Append("\n\n");
            }

            for (var s = 0; s < chapter.Sections.Count; s++)
            {
                if (s > 0)
                {
                    text.Append(SectionSeparator).Append("\n\n");
                }

                foreach (var paragraph in chapter.Sections[s].Paragraphs)
                {
                    text.Append(paragraph.Text).Append("\n\n");
                }
            }
        }

        return text.ToString().TrimEnd() + "\n";
    }

    /// <summary>
    /// Manuscript-styled HTML (F-17.4): Courier New, double-spaced, a half-inch first-line indent, each chapter on a new page and
    /// scenes separated by a centered "#". The styles are inline, because a word processor keeps those when text is pasted into it.
    /// </summary>
    public static string ToHtml(Manuscript manuscript)
    {
        ArgumentNullException.ThrowIfNull(manuscript);
        const string Font = "font-family:'Courier New',Courier,monospace;font-size:12pt;";
        var html = new StringBuilder();
        html.Append("<div style=\"").Append(Font).Append("line-height:2;\">");
        var lines = TitleLines(manuscript);
        for (var i = 0; i < lines.Count; i++)
        {
            html.Append(i == 0 ? "<p style=\"text-align:center;margin-top:3in;\">" : "<p style=\"text-align:center;\">")
                .Append(WebUtility.HtmlEncode(lines[i])).Append("</p>");
        }

        foreach (var chapter in manuscript.Chapters)
        {
            var heading = ChapterHeading(chapter);
            if (heading is not null)
            {
                html.Append("<h2 style=\"page-break-before:always;text-align:center;").Append(Font).Append("font-weight:normal;\">")
                    .Append(WebUtility.HtmlEncode(heading)).Append("</h2>");
            }
            else
            {
                html.Append("<p style=\"page-break-before:always;margin:0;\"></p>");
            }

            for (var s = 0; s < chapter.Sections.Count; s++)
            {
                if (s > 0)
                {
                    html.Append("<p style=\"text-align:center;\">").Append(SectionSeparator).Append("</p>");
                }

                AppendParagraphs(html, chapter.Sections[s].Paragraphs);
            }
        }

        return html.Append("</div>").ToString();
    }

    /// <summary>
    /// One document's paragraphs as manuscript-styled HTML (F-46.4): the body of a manuscript without a title page or chapters.
    /// Built from <see cref="ManuscriptBuilder.Paragraphs"/>, so it has the same quotes and spacing as the Word export.
    /// </summary>
    public static string ParagraphsToHtml(IReadOnlyList<ManuscriptParagraph> paragraphs)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        var html = new StringBuilder("<div style=\"font-family:'Courier New',Courier,monospace;font-size:12pt;line-height:2;\">");
        AppendParagraphs(html, paragraphs);
        return html.Append("</div>").ToString();
    }

    /// <summary>One document's paragraphs as plain text, one per line with a blank line between (F-46.2).</summary>
    public static string ParagraphsToPlainText(IReadOnlyList<ManuscriptParagraph> paragraphs)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        return paragraphs.Count == 0 ? "" : string.Join("\n\n", paragraphs.Select(p => p.Text)) + "\n";
    }

    private static void AppendParagraphs(StringBuilder html, IReadOnlyList<ManuscriptParagraph> paragraphs)
    {
        foreach (var paragraph in paragraphs)
        {
            html.Append("<p style=\"text-indent:0.5in;margin:0;\">");
            foreach (var run in paragraph.Runs)
            {
                var encoded = WebUtility.HtmlEncode(run.Text);
                if (run.Bold)
                {
                    encoded = $"<b>{encoded}</b>";
                }

                if (run.Italic)
                {
                    encoded = $"<i>{encoded}</i>";
                }

                if (run.Underline)
                {
                    encoded = $"<u>{encoded}</u>";
                }

                html.Append(encoded);
            }

            html.Append("</p>");
        }
    }
}
