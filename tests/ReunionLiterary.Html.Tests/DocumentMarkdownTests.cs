namespace ReunionLiterary.Html.Tests;

/// <summary>Markdown in and out for agents (W-14.5): the HTML still goes through the cleaner when it is saved.</summary>
public sealed class DocumentMarkdownTests
{
    private static readonly DocumentHtmlCleaner Cleaner = new();

    [Fact]
    public void A_tables_column_alignment_survives_the_round_trip_W14_5()
    {
        var html = Cleaner.Clean(DocumentMarkdown.ToHtml("| a | b | c | d |\n| :--- | :---: | ---: | --- |\n| 1 | 2 | 3 | 4 |"));

        var markdown = DocumentMarkdown.FromHtml(html);

        Assert.Contains("| :--- | :---: | ---: | --- |", markdown, StringComparison.Ordinal);
        Assert.True(DocumentMarkdown.RoundTrips(html, Cleaner));
    }

    /// <summary>A document read as Markdown and saved back unchanged: what a person wrote must come back as they wrote it.</summary>
    private static (string Before, string After) RoundTrip(string html)
    {
        var stored = Cleaner.Clean(html);
        var markdown = DocumentMarkdown.FromHtml(stored);
        return (DocumentMarkdown.Canonical(stored), DocumentMarkdown.Canonical(Cleaner.Clean(DocumentMarkdown.ToHtml(markdown))));
    }

    [Fact]
    public void Markdown_becomes_the_formatting_documents_use_W_14_5()
    {
        var html = DocumentMarkdown.ToHtml("# Title\n\nSome **bold** and *italic* text.\n\n- one\n- two");
        Assert.Contains("<h1>Title</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<strong>bold</strong>", html, StringComparison.Ordinal);
        Assert.Contains("<em>italic</em>", html, StringComparison.Ordinal);
        Assert.Contains("<li>one</li>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Raw_HTML_in_Markdown_is_text_not_markup_W_14_5()
    {
        var html = DocumentMarkdown.ToHtml("Hello <script>alert(1)</script>\n\n<div onclick=\"x\">block</div>");
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<div", html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_may_use_the_few_inline_tags_Markdown_has_no_syntax_for_W_14_5()
    {
        var html = DocumentMarkdown.ToHtml("H<sub>2</sub>O, E=mc<sup>2</sup>, <u>under</u>, one<br>two");
        Assert.Contains("H<sub>2</sub>O", html, StringComparison.Ordinal);
        Assert.Contains("mc<sup>2</sup>", html, StringComparison.Ordinal);
        Assert.Contains("<u>under</u>", html, StringComparison.Ordinal);
        Assert.Contains("one<br>two", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_document_reads_back_as_the_same_Markdown_W_14_5()
    {
        var markdown = DocumentMarkdown.FromHtml("<h2>Part</h2><p>Some <strong>bold</strong> and <em>italic</em> text.</p><ul><li>one</li><li>two</li></ul>");
        Assert.Contains("## Part", markdown, StringComparison.Ordinal);
        Assert.Contains("**bold**", markdown, StringComparison.Ordinal);
        Assert.Contains("*italic*", markdown, StringComparison.Ordinal);
        Assert.Contains("- one", markdown, StringComparison.Ordinal);
        Assert.Equal(DocumentMarkdown.ToHtml(markdown), DocumentMarkdown.ToHtml(DocumentMarkdown.FromHtml(DocumentMarkdown.ToHtml(markdown))));
    }

    /// <summary>Text that looks like Markdown syntax stays text (it used to turn into rules, headings, lists or code, or vanish).</summary>
    [Theory]
    [InlineData("<p>---</p>")]
    [InlineData("<p>***</p>")]
    [InlineData("<p>* * *</p>")]
    [InlineData("<p>___</p>")]
    [InlineData("<p>#</p>")]
    [InlineData("<p># x</p>")]
    [InlineData("<p>- x</p>")]
    [InlineData("<p>+ x</p>")]
    [InlineData("<p>&gt; quoted</p>")]
    [InlineData("<p>=</p>")]
    [InlineData("<p>Title</p><p>-</p>")]
    [InlineData("<p>1984. A year</p>")]
    [InlineData("<p>2) Two</p>")]
    [InlineData("<p>~~~</p><p>x</p>")]
    [InlineData("<p>```</p><p>after</p>")]
    [InlineData("<p>[note]: http://example.com/a</p><p>after</p>")]
    [InlineData("<p>See [1] and [^2] and ![x](y)</p>")]
    [InlineData("<p>~~x~~ ^x^ ==x== ++x++ ~x~ `x` *x* _x_ **x** __x__</p>")]
    [InlineData("<p>a\\*b and a\\b</p>")]
    [InlineData("<p>&amp;amp; and &amp;copy; and &amp;#169; and Tom &amp; Jerry</p>")]
    [InlineData("<p>&lt;b&gt;not bold&lt;/b&gt; &lt;http://example.com&gt; &lt;br&gt;</p>")]
    [InlineData("<p>a | b</p><p>--- | ---</p>")]
    [InlineData("<h2>Item #</h2><h3>C# ##</h3>")]
    [InlineData("<p>Wow!<a href=\"http://example.com/\">link</a></p>")]
    public void Literal_text_survives_the_round_trip_W_14_5(string html)
    {
        var (before, after) = RoundTrip(html);
        Assert.Equal(before, after);
    }

    /// <summary>Formatting Markdown can carry comes back the same.</summary>
    [Theory]
    [InlineData("<p>H<sub>2</sub>O and E=mc<sup>2</sup></p>")]
    [InlineData("<p><u>under</u>lined</p>")]
    [InlineData("<p>one<br>two<br>three</p>")]
    [InlineData("<p><br></p><p>after a blank line</p>")]
    [InlineData("<p>&nbsp;&nbsp;&nbsp;&nbsp;Indented paragraph</p>")]
    [InlineData("<p><strong><em>both</em></strong> and <em><strong>both</strong></em></p>")]
    [InlineData("<p>a<strong>b</strong>c and <strong>bold </strong>text and <del>gone</del></p>")]
    [InlineData("<p>Code: <code>a `b` c</code> and <code>`</code></p>")]
    [InlineData("<pre>line 1\n  ```\nline 3</pre>")]
    [InlineData("<p><a href=\"http://example.com/a?b=c&amp;d=e\" title=\"The &quot;title&quot;\">a <em>link</em></a></p>")]
    [InlineData("<p>Note<a href=\"#fn1\"><sup>1</sup></a></p>")]
    [InlineData("<p><img src=\"/images/a.png\" alt=\"A picture\"></p>")]
    [InlineData("<h1>One</h1><h2>Two</h2><h3>Three</h3><h4>Four</h4><h5>Five</h5><h6>Six</h6>")]
    [InlineData("<ul><li>one<ul><li>nested</li></ul></li><li>two</li></ul>")]
    [InlineData("<ol start=\"3\"><li>three</li><li>four</li></ol>")]
    [InlineData("<ul><li><p>loose</p></li><li><p>items</p></li></ul>")]
    [InlineData("<ul><li>-1 degrees</li><li>1. not a list</li></ul>")]
    [InlineData("<ul><li>a</li></ul><ul><li>b</li></ul>")]
    [InlineData("<blockquote><p>Quoted</p><p>Two paragraphs</p></blockquote>")]
    [InlineData("<p>Above</p><hr><p>Below</p>")]
    [InlineData("<table><thead><tr><th>Name</th><th>a | b</th></tr></thead><tbody><tr><td>one<br>two</td><td><strong>x</strong></td></tr></tbody></table>")]
    public void Formatting_Markdown_can_carry_survives_the_round_trip_W_14_5(string html)
    {
        var (before, after) = RoundTrip(html);
        Assert.Equal(before, after);
        Assert.True(DocumentMarkdown.RoundTrips(html, Cleaner));
    }

    /// <summary>Formatting Markdown can't carry: saving the document as Markdown would drop it, so the save is refused (W-14.5).</summary>
    [Theory]
    [InlineData("<p style=\"text-align: center\">Centred</p>")]
    [InlineData("<p><span style=\"color: red\">Red</span> text</p>")]
    [InlineData("<p><span style=\"font-family: Georgia\">Georgia</span></p>")]
    [InlineData("<table><thead><tr><th colspan=\"2\">Wide</th></tr></thead></table>")]
    [InlineData("<p><img src=\"/images/a.png\" alt=\"A\" width=\"20\"></p>")]
    [InlineData("<table><tbody><tr><td>no header</td></tr></tbody></table>")]
    public void Formatting_Markdown_cannot_carry_is_detected_W_14_5(string html)
    {
        Assert.False(DocumentMarkdown.RoundTrips(html, Cleaner));
    }

    [Fact]
    public void An_empty_document_round_trips_W_14_5()
    {
        Assert.True(DocumentMarkdown.RoundTrips("", Cleaner));
        Assert.Equal("", DocumentMarkdown.FromHtml(""));
    }
}
