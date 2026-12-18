namespace ReunionLiterary.Html.Tests;

/// <summary>Markdown in and out for agents (W-14.5): the HTML still goes through the cleaner when it is saved.</summary>
public sealed class DocumentMarkdownTests
{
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
        var html = DocumentMarkdown.ToHtml("Hello <script>alert(1)</script>");
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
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
}
