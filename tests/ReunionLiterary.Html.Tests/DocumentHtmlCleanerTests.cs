using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Html.Tests;

/// <summary>The document HTML pipeline (F-41.3, W-07.6).</summary>
public class DocumentHtmlCleanerTests
{
    private readonly DocumentHtmlCleaner _cleaner = new();

    [Theory]
    [InlineData("<p style=\"position: fixed; top: 0; left: 0; right: 0; bottom: 0; z-index: 9999\">Hi</p>", "<p>Hi</p>")]
    [InlineData("<div style=\"position: absolute; color: red\">Hi</div>", "<div style=\"color: rgba(255, 0, 0, 1)\">Hi</div>")]
    public void A_document_cannot_position_itself_over_the_app_F41_3(string html, string expected) =>
        Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("<P>One</P><P>Two</P>", "<p>One</p><p>Two</p>")]
    [InlineData("<html><head><title>T</title></head><body><p>Body only</p></body></html>", "<p>Body only</p>")]
    [InlineData("<p>a&nbsp;b</p>", "<p>a&nbsp;b</p>")]
    public void Normalizes_markup_F41_3(string html, string expected) => Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("<p>Hi<script>alert(1)</script></p>", "<p>Hi</p>")]
    [InlineData("<p onclick=\"x()\">Hi</p>", "<p>Hi</p>")]
    [InlineData("<img src=\"x\" onerror=\"alert(1)\">", "<img src=\"x\">")]
    [InlineData("<a href=\"javascript:alert(1)\">Hi</a>", "<a>Hi</a>")]
    [InlineData("<style>p { color: red }</style><p>Hi</p>", "<p>Hi</p>")]
    [InlineData("<iframe src=\"https://example.com\"></iframe><p>Hi</p>", "<p>Hi</p>")]
    public void Removes_scripts_and_event_handlers(string html, string expected) => Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("<img src=\"https://example.com/a.png\">", "<img>")]
    [InlineData("<img src=\"http://example.com/a.png\">", "<img>")]
    [InlineData("<img src=\"//example.com/a.png\">", "<img>")]
    [InlineData("<img src=\"data:image/svg+xml;base64,PHN2Zz4=\">", "<img>")]
    [InlineData("<p style=\"background-image: url(https://example.com/a.png)\">Hi</p>", "<p>Hi</p>")]
    public void Nothing_the_browser_fetches_by_itself_leaves_the_app_W07_6(string html, string expected) =>
        Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("<img src=\"data:image/png;base64,iVBORw0KGgo=\">")]
    [InlineData("<img src=\"images/a.png\">")]
    [InlineData("<img src=\"/images/a.png\">")]
    [InlineData("<a href=\"https://example.com/\">link</a>")]
    [InlineData("<a href=\"mailto:someone@example.com\">mail</a>")]
    public void Keeps_inline_images_app_paths_and_links(string html) => Assert.Equal(html, _cleaner.Clean(html));

    [Theory]
    [InlineData("<font color=\"#c0c0c0\">grey</font>", "<span style=\"color: rgba(192, 192, 192, 1)\">grey</span>")]
    [InlineData("<font face=\"Georgia\">serif</font>", "<span style=\"font-family: Georgia\">serif</span>")]
    [InlineData("<font size=\"5\">big</font>", "<span style=\"font-size: x-large\">big</span>")]
    [InlineData("<font size=\"+1\">bigger</font>", "<span style=\"font-size: large\">bigger</span>")]
    [InlineData("<font>plain</font>", "plain")]
    public void Turns_font_tags_into_styled_spans(string html, string expected) => Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("<p>text<br></p>", "<p>text</p>")]
    [InlineData("<p><b>bold</b><br></p>", "<p><b>bold</b></p>")]
    [InlineData("<p><br></p>", "<p><br></p>")]
    [InlineData("<p>text<br><br></p>", "<p>text<br><br></p>")]
    [InlineData("<p>one<br>two</p>", "<p>one<br>two</p>")]
    public void Removes_only_the_invisible_trailing_break_Phase0(string html, string expected) => Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("<p class=\"MsoNormal\">Word<o:p></o:p></p>", "<p>Word</p>")]
    [InlineData("<p><span>plain</span> <span style=\"color: red\">red</span></p>", "<p>plain <span style=\"color: rgba(255, 0, 0, 1)\">red</span></p>")]
    [InlineData("<form><input value=\"x\">Kept text</form>", "Kept text")]
    public void Unwraps_what_it_drops_so_text_stays(string html, string expected) => Assert.Equal(expected, _cleaner.Clean(html));

    [Theory]
    [InlineData("<P>Old <FONT color=red size=2>markup</FONT> here<BR></P><P>&nbsp;</P>")]
    [InlineData("<html><body><p class=x>Word<o:p>&nbsp;</o:p></p><div><unknown>tag</unknown></div></body></html>")]
    [InlineData("<ul><li>one<br></li><li>two</li></ul><table><tr><td>cell<br></td></tr></table>")]
    public void Cleaning_is_idempotent_and_keeps_the_word_count_R13(string html)
    {
        var once = _cleaner.Clean(html);

        Assert.Equal(once, _cleaner.Clean(once));
        Assert.Equal(WordCounter.CountHtml(html), WordCounter.CountHtml(once));
    }

    /// <summary>Never refused: an invisible character must not stop someone saving their writing.</summary>
    [Fact]
    public void Drops_characters_the_database_cannot_hold_F41_3() =>
        Assert.Equal("<p>abcd 😀</p>", _cleaner.Clean("<p>a\0b\ud83dc\ude00d 😀</p>"));
}
