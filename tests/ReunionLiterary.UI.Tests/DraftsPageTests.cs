using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The draft manager page (F-90) with bUnit on a real local database: the user's drafts beside the saved text, and what can be done with them.</summary>
public sealed class DraftsPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;

    public DraftsPageTests()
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

    private IRenderedComponent<DraftsPage> Open(Guid? node = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"universe/{_universe.Id:D}/drafts" + (node is { } id ? $"?node={id:D}" : ""));
        var page = Render<DraftsPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-drafts");
        return page;
    }

    private static string Text(IRenderedComponent<DraftsPage> page, string selector) =>
        System.Text.RegularExpressions.Regex.Replace(page.Find(selector).TextContent, "\\s+", " ").Trim();

    /// <summary>A series with a saved outline and a draft that began from it.</summary>
    private async Task<(NodeSnapshot Series, NodeSnapshot Outline, DocumentSnapshot Saved)> OutlineWithDraftAsync()
    {
        var nodes = Get<NodeService>();
        var documents = Get<DocumentService>();
        var series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        var outline = await nodes.CreateAsync(series.NodeId, _types["planningDocument"], "Outline");
        var saved = await documents.SaveAsync((await documents.GetAsync(outline.NodeId))!.RevisionId, "<p>The old dragon sleeps.</p>");
        await documents.AutoSaveAsync(saved.RevisionId, "<p>The dragon wakes up at last.</p>");
        return (series, outline, saved);
    }

    [Fact]
    public async Task The_draft_is_listed_with_its_document_and_owner_F901()
    {
        await OutlineWithDraftAsync();

        var page = Open();

        var card = Text(page, ".rl-drafts-list .rl-hit");
        Assert.Contains("Outline", card, StringComparison.Ordinal);
        Assert.Contains("Belongs to Series “Stormlight”", card, StringComparison.Ordinal);
        Assert.Contains("Draft of 6 words", card, StringComparison.Ordinal);
        Assert.DoesNotContain("Out of date", card, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Choosing_a_draft_shows_the_saved_text_beside_the_draft_F902()
    {
        var (_, outline, _) = await OutlineWithDraftAsync();

        var page = Open(outline.NodeId);

        Assert.Contains("The old dragon sleeps.", Text(page, "article[aria-label='The saved document'] .rl-rendered"), StringComparison.Ordinal);
        Assert.Contains("The dragon wakes up at last.", Text(page, "article[aria-label='The draft'] .rl-rendered"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_draft_that_began_before_the_latest_save_is_flagged_out_of_date_W042()
    {
        var (_, outline, saved) = await OutlineWithDraftAsync();
        var documents = Get<DocumentService>();
        await documents.SaveAsync(saved.RevisionId, "<p>Saved again.</p>");
        await documents.AutoSaveAsync(saved.RevisionId, "<p>A draft from the older text.</p>"); // began from the earlier revision

        var page = Open(outline.NodeId);

        Assert.Contains("Out of date. Saved by", Text(page, ".rl-drafts-list .rl-hit"), StringComparison.Ordinal);
        Assert.Contains("This draft is out of date", Text(page, ".rl-drafts-detail [role=status]"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Overwriting_takes_two_clicks_and_puts_the_draft_in_place_keeping_the_old_text_F903()
    {
        var (_, outline, saved) = await OutlineWithDraftAsync();
        var page = Open(outline.NodeId);
        var overwrite = page.FindAll(".rl-drafts-actions .rz-button").Single(b => b.TextContent.Contains("Overwrite", StringComparison.Ordinal));

        overwrite.Click();
        Assert.Equal("The old dragon sleeps.", (await Get<DocumentService>().GetAsync(outline.NodeId))!.PlainText.Trim()); // the first click only arms it
        page.WaitForAssertion(() => Assert.Contains(page.FindAll(".rl-drafts-actions .rz-button"), b => b.TextContent.Contains("Click again to overwrite", StringComparison.Ordinal))); // it re-renders armed a moment after the first click
        page.FindAll(".rl-drafts-actions .rz-button").Single(b => b.TextContent.Contains("Click again to overwrite", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() => Assert.Contains("now has the text of the draft", page.Find(".rl-message-done").TextContent, StringComparison.Ordinal));
        Assert.Equal("The dragon wakes up at last.", (await Get<DocumentService>().GetAsync(outline.NodeId))!.PlainText.Trim());
        Assert.Contains("old dragon", (await Get<DocumentService>().GetRevisionAsync(saved.RevisionId)).PlainText, StringComparison.Ordinal);
        Assert.Null(await Get<DocumentService>().GetAutoSaveAsync(outline.NodeId));
        Assert.Contains("no drafts", Text(page, ".rl-drafts"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_a_draft_leaves_the_saved_text_alone_F903()
    {
        var (_, outline, _) = await OutlineWithDraftAsync();
        var page = Open(outline.NodeId);

        page.FindAll(".rl-drafts-actions .rz-button").Single(b => b.TextContent.Contains("Delete this draft", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Contains(page.FindAll(".rl-drafts-actions .rz-button"), b => b.TextContent.Contains("Click again to delete", StringComparison.Ordinal))); // it re-renders armed a moment after the first click
        page.FindAll(".rl-drafts-actions .rz-button").Single(b => b.TextContent.Contains("Click again to delete", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() => Assert.Contains("Deleted the draft", page.Find(".rl-message-done").TextContent, StringComparison.Ordinal));
        Assert.Null(await Get<DocumentService>().GetAutoSaveAsync(outline.NodeId));
        Assert.Equal("The old dragon sleeps.", (await Get<DocumentService>().GetAsync(outline.NodeId))!.PlainText.Trim());
    }

    [Fact]
    public async Task The_draft_of_a_deleted_document_can_only_be_deleted_F903()
    {
        var (series, outline, _) = await OutlineWithDraftAsync();
        await Task.Delay(5);
        await Get<NodeService>().DeleteAsync(series.RevisionId);

        var page = Open(outline.NodeId);

        Assert.Contains("DELETED", Text(page, ".rl-drafts-list .rl-hit"), StringComparison.Ordinal);
        Assert.DoesNotContain(page.FindAll(".rl-drafts-actions .rz-button"), b => b.TextContent.Contains("Overwrite", StringComparison.Ordinal));
        Assert.Contains(page.FindAll(".rl-drafts-actions .rz-button"), b => b.TextContent.Contains("Delete this draft", StringComparison.Ordinal));
        Assert.Contains("can only be discarded", Text(page, ".rl-drafts-detail"), StringComparison.Ordinal);
    }

    [Fact]
    public void With_no_drafts_the_page_says_so()
    {
        var page = Open();

        Assert.Contains("You have no drafts waiting", Text(page, ".rl-drafts"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_tools_menu_opens_it()
    {
        await OutlineWithDraftAsync();
        var page = Open();

        page.Find("button.rl-topbar-link[aria-label=Tools]").Click();

        Assert.Contains(page.FindAll(".rl-tools-items a"), a => a.GetAttribute("href") == $"universe/{_universe.Id:D}/drafts");
    }

    [Fact]
    public void A_universe_that_doesnt_exist_says_so()
    {
        var missing = Guid.CreateVersion7();
        Services.GetRequiredService<NavigationManager>().NavigateTo($"universe/{missing:D}/drafts");
        var page = Render<DraftsPage>(p => p.Add(c => c.UniverseId, missing));

        page.WaitForAssertion(() => Assert.Contains("doesn't exist", page.Find(".rl-message").TextContent, StringComparison.Ordinal));
    }
}
