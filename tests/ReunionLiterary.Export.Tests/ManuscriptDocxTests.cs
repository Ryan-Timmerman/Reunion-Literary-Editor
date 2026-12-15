using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using DocumentFormat.OpenXml.Wordprocessing;
using ReunionLiterary.Core.Manuscripts;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Export;

namespace ReunionLiterary.Export.Tests;

/// <summary>The manuscript Word document (F-17): the file opens as a document and has the manuscript's structure and look.</summary>
public sealed class ManuscriptDocxTests
{
    [Fact]
    public void The_file_is_a_valid_Word_document_with_the_title_and_author_F17()
    {
        using var stream = new MemoryStream(ManuscriptDocx.ToBytes(Sample()));
        using var document = WordprocessingDocument.Open(stream, isEditable: false);

        Assert.Equal("Saga", document.PackageProperties.Title);
        Assert.Equal("Ada Lovelace", document.PackageProperties.Creator);
        Assert.NotNull(document.MainDocumentPart!.Document!.Body);
        Assert.Empty(new OpenXmlValidator().Validate(document, TestContext.Current.CancellationToken).Select(e => $"{e.Path?.XPath}: {e.Description}"));
    }

    [Fact]
    public void The_pages_are_the_title_page_then_a_page_per_chapter_with_a_hash_between_scenes_F17_3()
    {
        var paragraphs = Paragraphs();

        Assert.Equal("Saga", paragraphs[0].Text);
        Assert.Equal("by Ada Lovelace", paragraphs[1].Text);
        Assert.Equal("about 0 words", paragraphs[2].Text);
        Assert.Equal(["Chapter 1", "First scene.", "#", "Second scene.", "Chapter 2", "Next chapter."], paragraphs.Skip(3).Select(p => p.Text));
        var breaks = paragraphs.Where(p => p.BreaksPage).Select(p => p.Text);
        Assert.Equal(["Chapter 1", "Chapter 2"], breaks);
    }

    [Fact]
    public void The_look_is_set_in_the_styles_Courier_double_spaced_with_a_half_inch_indent_F17_4()
    {
        using var stream = new MemoryStream(ManuscriptDocx.ToBytes(Sample()));
        using var document = WordprocessingDocument.Open(stream, isEditable: false);
        var styles = document.MainDocumentPart!.StyleDefinitionsPart!.Styles!;

        var fonts = styles.DocDefaults!.RunPropertiesDefault!.RunPropertiesBaseStyle!.RunFonts!;
        Assert.Equal("Courier New", fonts.Ascii!.Value);
        Assert.Equal("24", styles.DocDefaults.RunPropertiesDefault.RunPropertiesBaseStyle.FontSize!.Val!.Value);
        Assert.Equal("480", styles.DocDefaults.ParagraphPropertiesDefault!.ParagraphPropertiesBaseStyle!.SpacingBetweenLines!.Line!.Value);
        var body = styles.Elements<Style>().Single(s => s.StyleId!.Value == "ManuscriptBody");
        Assert.Equal("720", body.StyleParagraphProperties!.Indentation!.FirstLine!.Value);
        Assert.Contains(document.MainDocumentPart.Document!.Body!.Descendants<ParagraphStyleId>(), s => s.Val!.Value == "ManuscriptBody");
    }

    [Fact]
    public void Bold_italic_and_underline_survive_and_spaces_are_kept()
    {
        var manuscript = new Manuscript("T", "", 3, [new ManuscriptChapter(1, "", [new ManuscriptSection([
            new ManuscriptParagraph([new ManuscriptRun("a "), new ManuscriptRun("b", Bold: true), new ManuscriptRun(" c ", Italic: true), new ManuscriptRun("d", Underline: true)]),
        ])])]);
        using var stream = new MemoryStream(ManuscriptDocx.ToBytes(manuscript));
        using var document = WordprocessingDocument.Open(stream, isEditable: false);

        var runs = document.MainDocumentPart!.Document!.Body!.Descendants<Run>().ToList();

        Assert.Contains(runs, r => r.InnerText == "b" && r.RunProperties!.Bold is not null);
        Assert.Contains(runs, r => r.InnerText == " c " && r.RunProperties!.Italic is not null);
        Assert.Contains(runs, r => r.InnerText == "d" && r.RunProperties!.Underline is not null);
        Assert.Contains(runs, r => r.InnerText == "a ");
    }

    [Fact]
    public void Characters_XML_cannot_hold_are_left_out_and_surrogate_pairs_stay()
    {
        var manuscript = new Manuscript("T\u0001", "A\v", 1, [new ManuscriptChapter(1, "", [new ManuscriptSection([
            new ManuscriptParagraph([new ManuscriptRun("a\vb \U0001F600 \uD83D")]),
        ])])]);
        using var stream = new MemoryStream(ManuscriptDocx.ToBytes(manuscript));
        using var document = WordprocessingDocument.Open(stream, isEditable: false);

        Assert.Equal("T", document.PackageProperties.Title);
        Assert.Equal("A", document.PackageProperties.Creator);
        Assert.Equal("ab \U0001F600 ", document.MainDocumentPart!.Document!.Body!.Elements<Paragraph>().Last().InnerText);
    }

    [Fact]
    public void A_manuscript_with_no_chapters_still_makes_a_title_page()
    {
        using var stream = new MemoryStream(ManuscriptDocx.ToBytes(new Manuscript("Empty", "", 0, [])));
        using var document = WordprocessingDocument.Open(stream, isEditable: false);

        Assert.Equal("Empty", document.MainDocumentPart!.Document!.Body!.Descendants<Paragraph>().First().InnerText);
    }

    private static List<(string Text, bool BreaksPage)> Paragraphs()
    {
        using var stream = new MemoryStream(ManuscriptDocx.ToBytes(Sample()));
        using var document = WordprocessingDocument.Open(stream, isEditable: false);
        return [.. document.MainDocumentPart!.Document!.Body!.Elements<Paragraph>()
            .Select(p => (p.InnerText, p.ParagraphProperties?.PageBreakBefore is not null))];
    }

    private static Manuscript Sample()
    {
        var book = Guid.CreateVersion7();
        Guid Id() => Guid.CreateVersion7();
        var c1 = Id();
        var s1 = Id();
        var s2 = Id();
        var c2 = Id();
        var s3 = Id();
        return ManuscriptBuilder.Build(book, "Saga", "Ada Lovelace", [
            new(c1, book, "One", ManuscriptRole.Chapter),
            new(s1, c1, "A", ManuscriptRole.Section),
            new(Id(), s1, "Text", ManuscriptRole.Text, "<p>First scene.</p>", 2),
            new(s2, c1, "B", ManuscriptRole.Section),
            new(Id(), s2, "Text", ManuscriptRole.Text, "<p>Second scene.</p>", 2),
            new(c2, book, "Two", ManuscriptRole.Chapter),
            new(s3, c2, "C", ManuscriptRole.Section),
            new(Id(), s3, "Text", ManuscriptRole.Text, "<p>Next chapter.</p>", 2),
        ]);
    }
}
