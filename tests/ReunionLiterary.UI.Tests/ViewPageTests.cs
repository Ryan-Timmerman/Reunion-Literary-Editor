using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>
/// The view page's flows with bUnit, on a real local database: pending edits applied when leaving (UI layout
/// decisions, "Unapplied edits"), edits to nodes deleted elsewhere, refused deletes, and the filter (F-23).
/// </summary>
public sealed class ViewPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;

    public ViewPageTests()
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

    /// <summary>Opens Reference Topics with <paramref name="node"/> selected, as its URL would.</summary>
    private IRenderedComponent<ViewPage> Open(NodeSnapshot node)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"universe/{_universe.Id:D}/view/referenceTopics?type=person&node={node.NodeId:D}");
        var page = Render<ViewPage>(p => p
            .Add(c => c.UniverseId, _universe.Id)
            .Add(c => c.ViewKey, "referenceTopics"));
        page.WaitForElement(".rl-editor-name");
        return page;
    }

    private static void TypeName(IRenderedComponent<ViewPage> page, string name) => page.Find("input.rl-editor-name").Input(name);

    private async Task<NodeSnapshot> CurrentAsync(Guid nodeId) => (await Get<SnapshotService>().GetNodeAsync(nodeId))!;

    [Fact]
    public async Task Losing_focus_in_the_name_saves_it_without_an_Apply_button_F101()
    {
        var ada = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var page = Open(ada);

        TypeName(page, "Ada Lovelace");
        Assert.Equal("Ada", (await CurrentAsync(ada.NodeId)).Name); // typing alone saves nothing
        page.Find("input.rl-editor-name").Blur();

        page.WaitForAssertion(() => Assert.Equal("Ada Lovelace", CurrentAsync(ada.NodeId).GetAwaiter().GetResult().Name));
        Assert.DoesNotContain(page.FindAll(".rl-editor .rz-button"), b => b.TextContent.Contains("Apply", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Leaving_the_page_applies_the_pending_edit()
    {
        var ada = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var page = Open(ada);

        TypeName(page, "Ada Lovelace");
        Services.GetRequiredService<NavigationManager>().NavigateTo("");

        page.WaitForAssertion(() => Assert.Equal("Ada Lovelace", CurrentAsync(ada.NodeId).GetAwaiter().GetResult().Name));
    }

    [Fact]
    public async Task An_edit_to_a_node_deleted_elsewhere_is_dropped_with_a_notice_and_the_click_goes_on()
    {
        var ada = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var page = Open(ada);
        TypeName(page, "Ada Lovelace");

        await Get<NodeService>().DeleteAsync(ada.RevisionId); // someone else, meanwhile
        Services.GetRequiredService<NavigationManager>().NavigateTo("");

        page.WaitForAssertion(() => Assert.Contains(Get<NotificationService>().Messages, n => n.Summary == "Your change wasn't saved"));
        Assert.EndsWith("/", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal); // not held on the page
    }

    [Fact]
    public async Task A_conflicting_edit_is_kept_and_rebased_W04_6()
    {
        var ada = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var page = Open(ada);
        TypeName(page, "Mine");

        await Get<NodeService>().EditAsync(ada.RevisionId, new NodeEdit("Theirs", "", Tag.Default)); // someone else
        page.Find("input.rl-editor-name").Blur(); // losing focus saves

        page.WaitForAssertion(() => Assert.Contains("changed this", page.Markup, StringComparison.Ordinal));
        Assert.Equal("Mine", page.Find("input.rl-editor-name").GetAttribute("value"));
        Assert.Equal("Theirs", (await CurrentAsync(ada.NodeId)).Name);

        page.FindAll(".rl-editor .rz-button").Single(b => b.TextContent.Contains("Save my change", StringComparison.Ordinal)).Click(); // replaces theirs knowingly
        page.WaitForAssertion(() => Assert.Equal("Mine", CurrentAsync(ada.NodeId).GetAwaiter().GetResult().Name));
    }

    [Fact]
    public async Task A_refused_delete_keeps_the_pending_edit()
    {
        var ada = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var page = Open(ada);
        TypeName(page, "Ada Lovelace");

        // Someone else's edit makes the page's copy stale, so the service refuses the delete (a conflict).
        await Get<NodeService>().EditAsync(ada.RevisionId, new NodeEdit("Renamed elsewhere", "", Tag.Default));
        page.Find(".rl-side-header .rz-button").Click(); // the ⋯ menu
        var delete = () => page.FindAll(".rl-menu-items .rz-button").Single();
        delete().Click();
        delete().Click();

        page.WaitForAssertion(() => Assert.Equal("Ada Lovelace", page.Find("input.rl-editor-name").GetAttribute("value")));
        Assert.False((await CurrentAsync(ada.NodeId)).IsDeleted);
    }

    [Fact]
    public async Task A_saved_filter_with_a_deleted_book_is_cleaned_up_F23()
    {
        var nodes = Get<NodeService>();
        var series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"]);
        var book = await nodes.CreateAsync(series.NodeId, _types["book"]);
        var ada = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        await Get<PreferenceService>().SetAsync(PreferenceKeys.BookFilter(_universe.Id), PreferenceKeys.FormatIds([book.NodeId]));
        await nodes.DeleteAsync(book.RevisionId);

        var page = Open(ada);

        // With the deleted book dropped, nothing filters: Ada is listed, and the preference is cleaned.
        page.WaitForAssertion(() => Assert.Contains("Ada", page.Find(".rl-grid").TextContent, StringComparison.Ordinal));
        Assert.Null(await Get<PreferenceService>().GetAsync(PreferenceKeys.BookFilter(_universe.Id)));
    }
}
