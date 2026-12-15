using Bunit;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.UI.Tests;

/// <summary>The document page's export menu (F-46): what each item gives the saver or the clipboard.</summary>
public sealed class DocumentExportMenuTests : BunitContext
{
    private const string Html = "<p>He said \"hi\" to <b>Ann</b>.</p><p>Second.</p>";
    private readonly Recorder _recorder = new();

    public DocumentExportMenuTests()
    {
        Services.AddScoped<IFileSaver>(_ => _recorder);
        Services.AddScoped<IRichClipboard>(_ => _recorder);
    }

    private IRenderedComponent<DocumentExportMenu> Open()
    {
        var menu = Render<DocumentExportMenu>(p => p.Add(c => c.Name, "Scene: One/Two").Add(c => c.Html, Html));
        menu.Find("button").Click(); // the "more" button opens the list
        return menu;
    }

    private static async Task ClickAsync(IRenderedComponent<DocumentExportMenu> menu, string text) =>
        await menu.FindAll(".rl-menu-item").Single(b => b.TextContent.Contains(text, StringComparison.Ordinal)).ClickAsync(new());

    [Fact]
    public async Task Save_as_text_writes_the_plain_text_under_a_safe_file_name_F46_1()
    {
        var menu = Open();

        await ClickAsync(menu, "text file");

        var file = Assert.Single(_recorder.Files);
        Assert.Equal("Scene One Two.txt", file.Name);
        Assert.Equal("text/plain", file.ContentType);
        Assert.Equal("He said \"hi\" to Ann.\nSecond.", System.Text.Encoding.UTF8.GetString(file.Data));
    }

    [Fact]
    public async Task Copy_as_text_puts_only_plain_text_on_the_clipboard_F46_2()
    {
        var menu = Open();

        await ClickAsync(menu, "Copy as text");

        Assert.Equal("He said \"hi\" to Ann.\nSecond.", _recorder.Text);
        Assert.Null(_recorder.Html);
    }

    [Fact]
    public async Task Copy_with_formatting_adds_the_documents_html_F46_3()
    {
        var menu = Open();

        await ClickAsync(menu, "Copy with formatting");

        Assert.Equal(Html, _recorder.Html);
    }

    [Fact]
    public async Task Copy_as_a_manuscript_curls_quotes_and_styles_the_paragraphs_F46_4()
    {
        var menu = Open();

        await ClickAsync(menu, "Copy as a manuscript");

        Assert.Equal("He said “hi” to Ann.\n\nSecond.\n", _recorder.Text);
        Assert.Contains("Courier New", _recorder.Html);
        Assert.Contains("<b>Ann</b>", _recorder.Html);
        Assert.Contains("text-indent:0.5in", _recorder.Html);
    }

    [Fact]
    public async Task A_refused_copy_is_reported_as_an_error()
    {
        _recorder.Allow = false;
        var menu = Open();

        await ClickAsync(menu, "Copy as text");

        Assert.Contains("HTTPS", menu.Find("[role=alert]").TextContent);
    }

    private sealed class Recorder : IFileSaver, IRichClipboard
    {
        public bool Allow { get; set; } = true;
        public List<(string Name, string ContentType, byte[] Data)> Files { get; } = [];
        public string? Text { get; private set; }
        public string? Html { get; private set; }

        public Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
        {
            Files.Add((fileName, contentType, data));
            return Task.FromResult("Saved.");
        }

        public Task<bool> CopyAsync(string plainText, string? html = null)
        {
            Text = plainText;
            Html = html;
            return Task.FromResult(Allow);
        }
    }
}
