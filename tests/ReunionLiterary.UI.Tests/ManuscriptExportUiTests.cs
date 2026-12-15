using Bunit;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The manuscript export menu items (F-17) with bUnit on a real local database, with the host's saver and clipboard faked.</summary>
public sealed class ManuscriptExportUiTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private readonly FakeSaver _saver = new();
    private readonly FakeClipboard _clipboard = new();
    private Guid _book;
    private Guid _person;

    public ManuscriptExportUiTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
        Services.AddScoped<IFileSaver>(_ => _saver);
        Services.AddScoped<IRichClipboard>(_ => _clipboard);
    }

    public async ValueTask InitializeAsync()
    {
        await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
        var universes = Get<UniverseService>();
        var nodes = Get<NodeService>();
        var universe = await universes.CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var types = (await universes.GetStructureRowsAsync(universe.Id)).NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        var series = await nodes.CreateAsync(universe.RootNodeId, types["series"], "Stormlight");
        var book = await nodes.CreateAsync(series.NodeId, types["book"], "Way of Kings: Part 1");
        _book = book.NodeId;
        var chapter = await nodes.CreateAsync(book.NodeId, types["chapter"], "Prelude");
        var scene = await nodes.CreateAsync(chapter.NodeId, types["scene"], "Kalak");
        var text = (await Get<SnapshotService>().GetChildrenAsync(scene.NodeId)).Single();
        await Get<DocumentService>().SaveAsync((await Get<DocumentService>().GetAsync(text.NodeId))!.RevisionId, "<p>Kalak rounded a rock.</p>");
        _person = (await nodes.CreateAsync(universe.RootNodeId, types["person"], "Ann")).NodeId;
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    [Fact]
    public async Task Export_docx_hands_the_saver_a_Word_file_named_after_the_book_F17()
    {
        var items = Render<ManuscriptExportItems>(p => p.Add(c => c.NodeId, _book));

        await items.FindAll("button")[0].ClickAsync(new());

        items.WaitForAssertion(() => Assert.Contains("Saved", items.Find("[role=status]").TextContent));
        var file = Assert.Single(_saver.Files);
        Assert.Equal("Way of Kings Part 1.docx", file.Name); // the colon is not allowed in a file name
        using var stream = new MemoryStream(file.Data);
        using var document = WordprocessingDocument.Open(stream, isEditable: false);
        Assert.Contains("Kalak rounded a rock.", document.MainDocumentPart!.Document!.Body!.InnerText);
    }

    [Fact]
    public async Task Copy_puts_plain_text_and_styled_HTML_on_the_clipboard_F17_5()
    {
        var items = Render<ManuscriptExportItems>(p => p.Add(c => c.NodeId, _book));

        await items.FindAll("button")[1].ClickAsync(new());

        items.WaitForAssertion(() => Assert.Contains("Copied", items.Find("[role=status]").TextContent));
        Assert.Contains("Kalak rounded a rock.", _clipboard.Text);
        Assert.Contains("Courier New", _clipboard.Html);
    }

    [Fact]
    public async Task A_refused_copy_says_why_instead_of_pretending()
    {
        _clipboard.Allow = false;
        var items = Render<ManuscriptExportItems>(p => p.Add(c => c.NodeId, _book));

        await items.FindAll("button")[1].ClickAsync(new());

        items.WaitForAssertion(() => Assert.Contains("HTTPS", items.Find("[role=alert]").TextContent));
    }

    [Fact]
    public async Task A_node_that_isnt_a_book_is_refused_with_a_message_F17_1()
    {
        var items = Render<ManuscriptExportItems>(p => p.Add(c => c.NodeId, _person));

        await items.FindAll("button")[0].ClickAsync(new());

        items.WaitForAssertion(() => Assert.Contains("isn't something that can be exported", items.Find("[role=alert]").TextContent));
        Assert.Empty(_saver.Files);
    }

    private sealed class FakeSaver : IFileSaver
    {
        public List<(string Name, string ContentType, byte[] Data)> Files { get; } = [];

        public Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
        {
            Files.Add((fileName, contentType, data));
            return Task.FromResult($"Saved to {fileName}.");
        }
    }

    private sealed class FakeClipboard : IRichClipboard
    {
        public bool Allow { get; set; } = true;
        public string? Text { get; private set; }
        public string? Html { get; private set; }

        public Task<bool> CopyAsync(string plainText, string? html = null)
        {
            Text = plainText;
            Html = html;
            return Task.FromResult(Allow);
        }
    }
}
