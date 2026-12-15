using ReunionLiterary.Core.Manuscripts;
using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Tests.Manuscripts;

/// <summary>Manuscript export rules (F-17.1 to F-17.4, F-46): structure by manuscript role, typography, the title page's count.</summary>
public sealed class ManuscriptTests
{
    private static readonly Guid s_book = Guid.CreateVersion7();

    [Theory]
    [InlineData(0, "0")]
    [InlineData(949, "900")]
    [InlineData(950, "1,000")]
    [InlineData(9_949, "9,900")]
    [InlineData(9_950, "10,000")]
    [InlineData(61_249, "61,000")]
    [InlineData(61_250, "61,500")]
    [InlineData(100_000, "100,000")]
    public void The_title_pages_word_count_is_rounded_to_100_below_10000_and_to_500_above_F17_2(int words, string expected) =>
        Assert.Equal(expected, ManuscriptTypography.ApproximateWords(words, System.Globalization.CultureInfo.InvariantCulture));

    [Theory]
    [InlineData("\"Hello,\" she said.", "“Hello,” she said.")]
    [InlineData("It's 'quoted' text", "It’s ‘quoted’ text")]
    [InlineData("He said, \"don't.\"", "He said, “don’t.”")]
    [InlineData("(\"in brackets\")", "(“in brackets”)")]
    [InlineData("a  b   c", "a b c")]
    [InlineData("a  b", "a b")]
    [InlineData("wait—\"what\"", "wait—“what”")]
    [InlineData("\"But I thought—\" he said.", "“But I thought—” he said.")]
    [InlineData("\"He said 'wait—'\"", "“He said ‘wait—’”")]
    public void Quotes_curl_and_spaces_collapse_F17_4(string text, string expected) =>
        Assert.Equal(expected, ManuscriptTypography.Format(text));

    [Fact]
    public void A_quote_at_the_start_of_a_run_is_judged_by_the_run_before_it_F17_4()
    {
        var paragraphs = ManuscriptBuilder.Paragraphs("<p>He said <i>\"never\"</i> twice.</p>");

        Assert.Equal("He said “never” twice.", Assert.Single(paragraphs).Text);
        Assert.Contains(paragraphs[0].Runs, r => r.Italic && r.Text == "“never”");
    }

    [Fact]
    public void Paragraphs_come_from_blocks_and_line_breaks_and_keep_bold_italic_and_underline()
    {
        var paragraphs = ManuscriptBuilder.Paragraphs("<p>One <b>bold</b> <u>under</u></p><p></p><div>Two<br>Three</div>");

        Assert.Equal(["One bold under", "Two", "Three"], paragraphs.Select(p => p.Text));
        Assert.Contains(paragraphs[0].Runs, r => r.Bold && r.Text == "bold");
        Assert.Contains(paragraphs[0].Runs, r => r.Underline && r.Text == "under");
    }

    [Fact]
    public void A_quote_after_a_dash_is_judged_by_the_run_after_it_F17_4()
    {
        Assert.Equal("“I—” he said.", Assert.Single(ManuscriptBuilder.Paragraphs("<p>\"I<i>—\"</i> he said.</p>")).Text);
        Assert.Equal("wait—“what”", Assert.Single(ManuscriptBuilder.Paragraphs("<p>wait—\"<i>what</i>\"</p>")).Text);
    }

    [Fact]
    public void Inline_styles_win_over_tags_as_in_text_pasted_from_Google_Docs()
    {
        var runs = Assert.Single(ManuscriptBuilder.Paragraphs(
            "<b style=\"font-weight: normal\"><p><span style=\"font-style: italic\">a</span><span style=\"font-weight: 700\">b</span><span style=\"text-decoration: underline\">c</span>d</p></b>")).Runs;

        Assert.Equal([new("a", Italic: true), new("b", Bold: true), new("c", Underline: true), new("d")], runs);
    }

    [Fact]
    public void An_empty_chapter_takes_no_number_and_text_after_a_chapter_is_not_part_of_it_F17_3()
    {
        var (c1, c2, c3, epilogue) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        var manuscript = ManuscriptBuilder.Build(s_book, "T", "", [
            new(c1, s_book, "One", ManuscriptRole.Chapter),
            new(Guid.CreateVersion7(), c1, "Text", ManuscriptRole.Text, "<p>First.</p>", 1),
            new(c2, s_book, "Unwritten", ManuscriptRole.Chapter),
            new(c3, s_book, "Three", ManuscriptRole.Chapter),
            new(Guid.CreateVersion7(), c3, "Text", ManuscriptRole.Text, "<p>Last.</p>", 1),
            new(epilogue, s_book, "Epilogue", ManuscriptRole.Section),
            new(Guid.CreateVersion7(), epilogue, "Text", ManuscriptRole.Text, "<p>After.</p>", 1),
        ]);

        Assert.Equal([1, 2, null], manuscript.Chapters.Select(c => c.Number));
        Assert.Equal(["First.", "Last.", "After."], manuscript.Chapters.Select(c => c.Sections.Single().Paragraphs.Single().Text));
    }

    [Fact]
    public void Scripts_and_empty_documents_add_nothing()
    {
        Assert.Empty(ManuscriptBuilder.Paragraphs(""));
        Assert.Empty(ManuscriptBuilder.Paragraphs("<p>  </p><script>x()</script>"));
    }

    [Fact]
    public void Chapters_start_pages_and_scenes_are_sections_in_reading_order_F17_3()
    {
        var manuscript = Build();

        Assert.Equal(2, manuscript.Chapters.Count);
        Assert.Equal([1, 2], manuscript.Chapters.Select(c => c.Number));
        Assert.Equal(2, manuscript.Chapters[0].Sections.Count);
        Assert.Equal(["First scene."], manuscript.Chapters[0].Sections[0].Paragraphs.Select(p => p.Text));
        Assert.Equal(["Second scene.", "Same scene again."], manuscript.Chapters[0].Sections[1].Paragraphs.Select(p => p.Text));
        Assert.Equal(["Next chapter."], manuscript.Chapters[1].Sections.Single().Paragraphs.Select(p => p.Text));
        Assert.Equal(12, manuscript.Words);
    }

    [Fact]
    public void Nodes_outside_the_manuscript_are_ignored_and_text_outside_a_chapter_has_no_heading()
    {
        var elsewhere = Guid.CreateVersion7();
        var section = Guid.CreateVersion7();
        var manuscript = ManuscriptBuilder.Build(s_book, "T", "", [
            new(section, s_book, "Scene", ManuscriptRole.Section),
            new(Guid.CreateVersion7(), section, "Text", ManuscriptRole.Text, "<p>Inside.</p>", 1),
            new(Guid.CreateVersion7(), elsewhere, "Text", ManuscriptRole.Text, "<p>Outside.</p>", 1),
        ]);

        var chapter = Assert.Single(manuscript.Chapters);
        Assert.Null(chapter.Number);
        Assert.Equal("Inside.", chapter.Sections.Single().Paragraphs.Single().Text);
        Assert.Equal(1, manuscript.Words);
        Assert.Equal("T\nabout 0 words\n\nInside.\n", ManuscriptRenderer.ToPlainText(manuscript));
    }

    [Fact]
    public void Plain_text_has_the_title_page_chapter_headings_and_hash_separators_F46_1()
    {
        var text = ManuscriptRenderer.ToPlainText(Build());

        Assert.StartsWith("Saga\nby Ada Lovelace\nabout 0 words\n\n\nChapter 1\n\nFirst scene.\n\n#\n\nSecond scene.", text);
        Assert.Contains("\n\nChapter 2\n\nNext chapter.", text);
        Assert.EndsWith("Next chapter.\n", text);
    }

    [Fact]
    public void The_author_line_is_left_out_when_no_author_is_set()
    {
        var manuscript = Build() with { Author = "" };

        Assert.StartsWith("Saga\nabout 0 words", ManuscriptRenderer.ToPlainText(manuscript));
    }

    [Fact]
    public void Html_is_styled_inline_and_encodes_text_F46_4()
    {
        var manuscript = ManuscriptBuilder.Build(s_book, "A & B <C>", "X", [
            new(Guid.CreateVersion7(), s_book, "Ch", ManuscriptRole.Chapter),
        ]) with { Chapters = [new ManuscriptChapter(1, "Ch", [new ManuscriptSection([new ManuscriptParagraph([new ManuscriptRun("1 < 2", Italic: true)])])])] };

        var html = ManuscriptRenderer.ToHtml(manuscript);

        Assert.Contains("A &amp; B &lt;C&gt;", html);
        Assert.Contains("Courier New", html);
        Assert.Contains("line-height:2", html);
        Assert.Contains("text-indent:0.5in", html);
        Assert.Contains("page-break-before:always", html);
        Assert.Contains("<i>1 &lt; 2</i>", html);
    }

    /// <summary>Chapter 1 (two scenes: one paragraph, then two) and Chapter 2 (one scene), each scene's text in a Text node.</summary>
    private static Manuscript Build()
    {
        Guid Id() => Guid.CreateVersion7();
        var c1 = Id();
        var s1 = Id();
        var s2 = Id();
        var c2 = Id();
        var s3 = Id();
        return ManuscriptBuilder.Build(s_book, "Saga", "Ada Lovelace", [
            new(c1, s_book, "One", ManuscriptRole.Chapter),
            new(s1, c1, "A", ManuscriptRole.Section),
            new(Id(), s1, "Text", ManuscriptRole.Text, "<p>First scene.</p>", 2),
            new(s2, c1, "B", ManuscriptRole.Section),
            new(Id(), s2, "Text", ManuscriptRole.Text, "<p>Second scene.</p><p>Same scene again.</p>", 6),
            new(c2, s_book, "Two", ManuscriptRole.Chapter),
            new(s3, c2, "C", ManuscriptRole.Section),
            new(Id(), s3, "Text", ManuscriptRole.Text, "<p>Next chapter.</p>", 4),
        ]);
    }
}
