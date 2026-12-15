using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using ReunionLiterary.Core.Manuscripts;

namespace ReunionLiterary.Export;

/// <summary>
/// Writes a <see cref="Manuscript"/> as a Word document (F-17): Courier New 12 pt, double-spaced, a half-inch first-line indent,
/// a title page, each chapter on a new page under "Chapter N", and a centered "#" between scenes. The look is set once in the
/// document's defaults and styles, so changing the font in Word changes the whole manuscript.
/// </summary>
public static class ManuscriptDocx
{
    private const string FontName = "Courier New";
    private const string HalfPoints12 = "24";
    private const string DoubleSpacing = "480";
    private const string HalfInch = "720";
    private const string BodyStyle = "ManuscriptBody";
    private const string CenteredStyle = "ManuscriptCentered";
    private const string HeadingStyle = "ManuscriptChapter";

    /// <summary>The Word document's MIME type, for a download.</summary>
    public const string ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    /// <summary>The document as bytes.</summary>
    public static byte[] ToBytes(Manuscript manuscript)
    {
        using var stream = new MemoryStream();
        Write(manuscript, stream);
        return stream.ToArray();
    }

    /// <summary>Writes the document to <paramref name="stream"/>, which must be seekable (an Open XML package is a zip).</summary>
    public static void Write(Manuscript manuscript, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(manuscript);
        ArgumentNullException.ThrowIfNull(stream);

        using var package = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document);
        package.PackageProperties.Title = XmlText(manuscript.Title);
        package.PackageProperties.Creator = XmlText(manuscript.Author);

        var main = package.AddMainDocumentPart();
        main.AddNewPart<StyleDefinitionsPart>().Styles = Styles();
        var body = new Body();
        main.Document = new Document(body);

        var title = ManuscriptRenderer.TitleLines(manuscript);
        for (var i = 0; i < title.Count; i++)
        {
            // The title sits a third of the way down the page.
            body.Append(Paragraph(CenteredStyle, [new ManuscriptRun(title[i])], beforeTwips: i == 0 ? 4320 : null));
        }

        foreach (var chapter in manuscript.Chapters)
        {
            var heading = ManuscriptRenderer.ChapterHeading(chapter);
            if (heading is not null)
            {
                body.Append(Paragraph(HeadingStyle, [new ManuscriptRun(heading)], pageBreakBefore: true));
            }

            var first = heading is null;
            for (var s = 0; s < chapter.Sections.Count; s++)
            {
                if (s > 0)
                {
                    body.Append(Paragraph(CenteredStyle, [new ManuscriptRun(ManuscriptRenderer.SectionSeparator.ToString())]));
                }

                foreach (var paragraph in chapter.Sections[s].Paragraphs)
                {
                    body.Append(Paragraph(BodyStyle, paragraph.Runs, pageBreakBefore: first));
                    first = false;
                }
            }
        }

        // US Letter with one-inch margins, the manuscript standard.
        body.Append(new SectionProperties(
            new PageSize { Width = 12240, Height = 15840 },
            new PageMargin { Top = 1440, Right = 1440, Bottom = 1440, Left = 1440, Header = 720, Footer = 720, Gutter = 0 }));
        main.Document.Save();
    }

    private static Paragraph Paragraph(string style, IReadOnlyList<ManuscriptRun> runs, bool pageBreakBefore = false, int? beforeTwips = null)
    {
        var properties = new ParagraphProperties(new ParagraphStyleId { Val = style });
        if (pageBreakBefore)
        {
            properties.Append(new PageBreakBefore());
        }

        if (beforeTwips is { } before)
        {
            properties.Append(new SpacingBetweenLines { Before = before.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }

        var paragraph = new Paragraph(properties);
        foreach (var run in runs)
        {
            var runProperties = new RunProperties();
            if (run.Bold)
            {
                runProperties.Append(new Bold());
            }

            if (run.Italic)
            {
                runProperties.Append(new Italic());
            }

            if (run.Underline)
            {
                runProperties.Append(new Underline { Val = UnderlineValues.Single });
            }

            var element = new Run(new Text(XmlText(run.Text)) { Space = SpaceProcessingModeValues.Preserve });
            if (runProperties.HasChildren)
            {
                element.PrependChild(runProperties);
            }

            paragraph.Append(element);
        }

        return paragraph;
    }

    /// <summary>The text without the characters XML can't hold (a vertical tab pasted from somewhere, half a surrogate pair), which would fail the save.</summary>
    private static string XmlText(string text)
    {
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (XmlConvert.IsXmlChar(text[i]))
            {
                result.Append(text[i]);
            }
            else if (i + 1 < text.Length && char.IsSurrogatePair(text[i], text[i + 1]))
            {
                result.Append(text[i]).Append(text[++i]);
            }
        }

        return result.ToString();
    }

    private static Styles Styles() => new(
        new DocDefaults(
            new RunPropertiesDefault(new RunPropertiesBaseStyle(
                new RunFonts { Ascii = FontName, HighAnsi = FontName, ComplexScript = FontName, EastAsia = FontName },
                new FontSize { Val = HalfPoints12 },
                new FontSizeComplexScript { Val = HalfPoints12 })),
            new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(
                new SpacingBetweenLines { After = "0", Line = DoubleSpacing, LineRule = LineSpacingRuleValues.Auto }))),
        ParagraphStyle("Normal", "Normal", isDefault: true),
        ParagraphStyle(BodyStyle, "Manuscript Body", isDefault: false, new Indentation { FirstLine = HalfInch }),
        ParagraphStyle(CenteredStyle, "Manuscript Centered", isDefault: false, new Justification { Val = JustificationValues.Center }),
        ParagraphStyle(HeadingStyle, "Manuscript Chapter", isDefault: false, new KeepNext(), new Justification { Val = JustificationValues.Center })); // in the order the schema wants

    private static Style ParagraphStyle(string id, string name, bool isDefault, params OpenXmlElement[] properties) => new(
        new StyleName { Val = name },
        id == "Normal" ? new PrimaryStyle() : new BasedOn { Val = "Normal" },
        new StyleParagraphProperties(properties.Select(p => p.CloneNode(deep: true))))
    {
        Type = StyleValues.Paragraph,
        StyleId = id,
        Default = isDefault ? true : null,
    };
}
