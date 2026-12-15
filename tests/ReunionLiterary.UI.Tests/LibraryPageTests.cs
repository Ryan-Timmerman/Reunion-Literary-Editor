using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The historical library page (F-92) with bUnit on a real local database: every document ever, deleted ones too, read-only.</summary>
public sealed class LibraryPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;

    public LibraryPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync()
    {
        await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
        _universe = await Get<UniverseService>().CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var structure = await Get<UniverseService>().GetStructureRowsAsync(_universe.Id);
        _types = structure.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    private IRenderedComponent<LibraryPage> Open(LibraryForm? form = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo((form ?? new LibraryForm("", false, LibrarySort.Recent, null, null)).ToUrl(_universe.Id));
        var page = Render<LibraryPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-library");
        return page;
    }

    private static string Text(IRenderedComponent<LibraryPage> page, string selector) =>
        System.Text.RegularExpressions.Regex.Replace(page.Find(selector).TextContent, "\\s+", " ").Trim();

    /// <summary>A series with an outline saved twice, and a second series whose outline is deleted with it.</summary>
    private async Task<(NodeSnapshot Live, NodeSnapshot Gone)> TwoOutlinesAsync()
    {
        var nodes = Get<NodeService>();
        var documents = Get<DocumentService>();
        var live = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        var outline = await nodes.CreateAsync(live.NodeId, _types["planningDocument"], "Outline");
        await documents.SaveAsync((await documents.GetAsync(outline.NodeId))!.RevisionId, "<p>The old dragon sleeps.</p>");
        await Task.Delay(5);
        await documents.SaveAsync((await documents.GetAsync(outline.NodeId))!.RevisionId, "<p>Rewritten completely.</p>");
        var doomed = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Cut series");
        var secret = await nodes.CreateAsync(doomed.NodeId, _types["planningDocument"], "Cut plan");
        await documents.SaveAsync((await documents.GetAsync(secret.NodeId))!.RevisionId, "<p>Secret plans of the cut series.</p>");
        await nodes.DeleteAsync(doomed.RevisionId);
        return (outline, secret);
    }

    [Fact]
    public async Task Every_document_is_listed_and_the_deleted_one_is_marked_F921()
    {
        await TwoOutlinesAsync();

        var page = Open();

        var items = page.FindAll(".rl-library-item");
        Assert.Equal(2, items.Count);
        var live = items.Single(i => i.TextContent.Contains("Outline", StringComparison.Ordinal));
        var gone = items.Single(i => i.TextContent.Contains("Cut plan", StringComparison.Ordinal));
        Assert.DoesNotContain("DELETED", live.TextContent, StringComparison.Ordinal);
        Assert.Contains("DELETED", gone.TextContent, StringComparison.Ordinal);
        Assert.Contains("Belongs to Series “Cut series” (deleted)", System.Text.RegularExpressions.Regex.Replace(gone.TextContent, "\\s+", " "), StringComparison.Ordinal);
        Assert.Contains("Belongs to Series “Stormlight”", System.Text.RegularExpressions.Regex.Replace(live.TextContent, "\\s+", " "), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_documents_revisions_and_the_text_of_each_can_be_read_F922()
    {
        var (outline, _) = await TwoOutlinesAsync();
        var revisions = await Get<DocumentService>().GetRevisionsAsync(outline.NodeId);

        var newest = Open(new LibraryForm("", false, LibrarySort.Recent, outline.NodeId, null));
        Assert.Equal(3, newest.FindAll(".rl-library-revisions tbody tr").Count);
        Assert.Contains("Rewritten completely.", Text(newest, ".rl-library-viewer .rl-rendered"), StringComparison.Ordinal);
        Assert.Contains("Latest", Text(newest, ".rl-library-revisions tbody tr"), StringComparison.Ordinal); // the first row is the newest
        Assert.Contains("Outline", Text(newest, ".rl-library-revisions tbody tr"), StringComparison.Ordinal); // the name then

        var older = Open(new LibraryForm("", false, LibrarySort.Recent, outline.NodeId, revisions[1].RevisionId));
        Assert.Contains("The old dragon sleeps.", Text(older, ".rl-library-viewer .rl-rendered"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deleted_documents_text_can_still_be_read_and_it_offers_no_way_to_open_it_F921()
    {
        var (_, secret) = await TwoOutlinesAsync();

        var page = Open(new LibraryForm("", false, LibrarySort.Recent, secret.NodeId, null));

        Assert.Contains("Secret plans of the cut series.", Text(page, ".rl-library-viewer .rl-rendered"), StringComparison.Ordinal);
        Assert.Empty(page.FindAll(".rl-library-revisions a[href$='/history']"));
        Assert.DoesNotContain("Open it", page.Find(".rl-library-revisions").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_live_document_links_to_opening_it_and_its_version_history()
    {
        var (outline, _) = await TwoOutlinesAsync();

        var page = Open(new LibraryForm("", false, LibrarySort.Recent, outline.NodeId, null));

        Assert.Contains(page.FindAll(".rl-library-revisions a"), a => a.GetAttribute("href") == DocumentUrls.History(_universe.Id, outline.NodeId));
        Assert.Contains("Open it", Text(page, ".rl-library-revisions .rl-link"), StringComparison.Ordinal); // a DocumentLink: how it opens is the host's (a tab on the web)
    }

    [Fact]
    public async Task The_list_can_show_only_deleted_documents_or_those_matching_a_name_F921()
    {
        await TwoOutlinesAsync();

        var deleted = Open(new LibraryForm("", true, LibrarySort.Recent, null, null));
        Assert.Equal("Cut plan", Text(deleted, ".rl-library-item .rl-hit-name"));
        Assert.Single(deleted.FindAll(".rl-library-item"));

        var named = Open(new LibraryForm("outl", false, LibrarySort.Name, null, null));
        Assert.Equal("Outline", Text(named, ".rl-library-item .rl-hit-name"));
        Assert.Single(named.FindAll(".rl-library-item"));

        var none = Open(new LibraryForm("zzz", false, LibrarySort.Recent, null, null));
        Assert.Contains("No document matches", Text(none, ".rl-library-documents"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_library_is_read_only_F921()
    {
        var (outline, _) = await TwoOutlinesAsync();

        var page = Open(new LibraryForm("", false, LibrarySort.Recent, outline.NodeId, null));

        Assert.Empty(page.FindAll(".rl-library textarea, .rl-library .rl-editor, .rl-library button.rl-danger"));
        Assert.Contains("Nothing here can be changed", Text(page, ".rl-library > .rl-hint"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_tools_menu_opens_it()
    {
        await TwoOutlinesAsync();
        var page = Open();

        page.Find("button.rl-topbar-link[aria-label=Tools]").Click();

        Assert.Contains(page.FindAll(".rl-tools-items a"), a => a.GetAttribute("href") == $"universe/{_universe.Id:D}/library");
    }

    [Fact]
    public void An_empty_library_says_so()
    {
        var page = Open();

        Assert.Contains("No document has had text saved yet", Text(page, ".rl-library-documents"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_universe_that_doesnt_exist_says_so()
    {
        var missing = Guid.CreateVersion7();
        Services.GetRequiredService<NavigationManager>().NavigateTo($"universe/{missing:D}/library");
        var page = Render<LibraryPage>(p => p.Add(c => c.UniverseId, missing));

        page.WaitForAssertion(() => Assert.Contains("doesn't exist", page.Find(".rl-message").TextContent, StringComparison.Ordinal));
    }
}
