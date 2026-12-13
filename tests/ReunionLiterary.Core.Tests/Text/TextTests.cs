using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Core.Tests.Text;

public class WordCounterTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("   \n\t ", 0)]
    [InlineData("one", 1)]
    [InlineData("one two  three", 3)]
    [InlineData("end.\nStart again", 3)]                 // line breaks separate words
    [InlineData("a b", 2)]                           // so do non-breaking spaces
    [InlineData("“Hello,” she said.", 3)]                 // quote marks don't hide words
    [InlineData("don’t well-known O'Brien", 3)]
    [InlineData("In 1984 it rained", 4)]                  // numbers are words
    [InlineData("wait — what … *", 2)]                    // punctuation alone isn't
    [InlineData("#", 0)]                                  // scene separators don't count
    [InlineData("Ça va? Größe naïve", 4)]
    public void Counts_words(string? text, int expected) => Assert.Equal(expected, WordCounter.Count(text));

    [Theory]
    [InlineData("你好世界", 4)]                            // each Han character is a word
    [InlineData("こんにちは", 5)]                          // so is each kana
    [InlineData("我爱 Blazor 和 C#", 5)]                   // mixed: 我 爱 Blazor 和 C#
    [InlineData("abc漢def", 3)]                           // letters around CJK count separately
    [InlineData("𠀀𠀁", 2)]                                // characters outside the BMP (surrogate pairs)
    public void Counts_chinese_and_japanese_characters_individually(string text, int expected) =>
        Assert.Equal(expected, WordCounter.Count(text));

    [Fact]
    public void CountHtml_counts_text_not_markup()
    {
        const string html = "<p>The <b>quick</b> brown fox.</p><p>Jumps&nbsp;over</p><ul><li>the</li><li>lazy</li></ul>dog<br>again";
        Assert.Equal(10, WordCounter.CountHtml(html)); // The quick brown fox. Jumps over the lazy dog again
    }
}

public class HtmlTextTests
{
    [Fact]
    public void Blocks_and_line_breaks_become_lines()
    {
        const string html = "<h1>Title</h1><p>First  para\n graph.</p><div>Second<br>line</div><ul><li>One</li><li>Two</li></ul>";
        Assert.Equal("Title\nFirst para graph.\nSecond\nline\nOne\nTwo", HtmlText.ToPlainText(html));
    }

    [Fact]
    public void Line_breaks_inside_pre_are_kept() =>
        Assert.Equal("line one\nline two", HtmlText.ToPlainText("<pre>line one\nline two</pre>"));

    [Fact]
    public void Inline_elements_do_not_split_words()
    {
        Assert.Equal("Hello world", HtmlText.ToPlainText("<p>Hel<b>lo</b> <i>wor</i>ld</p>"));
    }

    [Fact]
    public void Entities_are_decoded_and_scripts_dropped()
    {
        Assert.Equal("Tom & Jerry “quoted” café",
            HtmlText.ToPlainText("<p>Tom &amp; Jerry &ldquo;quoted&rdquo; caf&eacute;<script>alert('x')</script><style>p{}</style></p>"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<p></p><p>  </p>")]
    public void Empty_documents_give_empty_text(string? html) => Assert.Equal("", HtmlText.ToPlainText(html));

    [Fact]
    public void Full_documents_use_the_body_only()
    {
        Assert.Equal("Body text", HtmlText.ToPlainText("<html><head><title>Not this</title></head><body><p>Body text</p></body></html>"));
    }
}
