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

/// <summary>The search page (F-60) with bUnit, on a real local database: what it asks, what it shows, and what ends up in its address (F-103).</summary>
public sealed class SearchPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;
    private NodeSnapshot _series = default!, _outline = default!, _ada = default!;

    public SearchPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(new EditorTimings { SearchDelay = TimeSpan.FromMilliseconds(30) });
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync()
    {
        await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
        _universe = await Get<UniverseService>().CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var structure = await Get<UniverseService>().GetStructureRowsAsync(_universe.Id);
        _types = structure.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);

        var nodes = Get<NodeService>();
        _series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        _outline = await nodes.CreateAsync(_series.NodeId, _types["planningDocument"], "Outline");
        await Get<DocumentService>().SaveAsync((await Get<DocumentService>().GetAsync(_outline.NodeId))!.RevisionId, "<p>The old dragon sleeps beneath the mountain.</p>");
        var ada = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        _ada = await nodes.EditAsync(ada.RevisionId, new NodeEdit("Ada", "A dragon rider from the north", Core.Tags.Tag.Default));
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    private NavigationManager Navigation => Get<NavigationManager>();

    /// <summary>Opens the search page at <paramref name="query"/> (an address's query string), as a link would.</summary>
    private IRenderedComponent<SearchPage> Open(string query = "")
    {
        Navigation.NavigateTo($"universe/{_universe.Id:D}/search{query}");
        var page = Render<SearchPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-search-box");
        return page;
    }

    private static string[] Titles(IRenderedComponent<SearchPage> page) =>
        [.. page.FindAll(".rl-hit .rl-hit-title").Select(t => t.TextContent.Trim())];

    private static void Tab(IRenderedComponent<SearchPage> page, string text) =>
        page.FindAll(".rl-subtab").Single(t => t.TextContent.Contains(text, StringComparison.Ordinal)).Click();

    private static void Check(IRenderedComponent<SearchPage> page, string label, bool value) =>
        page.FindAll(".rl-search label").Single(l => l.TextContent.Contains(label, StringComparison.Ordinal)).QuerySelector("input")!.Change(value);

    [Fact]
    public void The_address_says_what_to_search_and_the_hits_are_listed_F60()
    {
        var page = Open("?q=dragon");

        page.WaitForAssertion(() => Assert.Equal(["Series Stormlight - Outline"], Titles(page)));
        Assert.Contains("Documents (1)", page.FindAll(".rl-subtab")[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("Names and descriptions (1)", page.FindAll(".rl-subtab")[1].TextContent, StringComparison.Ordinal);
        Assert.Equal("dragon", page.Find(".rl-hit-excerpt mark").TextContent);
        Assert.Equal("dragon", page.Find("input.rl-search-box").GetAttribute("value"));
    }

    [Fact]
    public void Names_and_descriptions_are_the_other_tab_and_link_to_the_node_F602()
    {
        var page = Open("?q=dragon");
        page.WaitForElement(".rl-hit");

        Tab(page, "Names and descriptions");

        var hit = page.Find(".rl-hit");
        Assert.Contains("Ada", hit.QuerySelector(".rl-hit-title")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("Person", hit.QuerySelector(".rl-hit-type")!.TextContent, StringComparison.Ordinal);
        Assert.Equal($"universe/{_universe.Id:D}/view/referenceTopics?type=person&node={_ada.NodeId:D}", hit.QuerySelector("a.rl-hit-link")!.GetAttribute("href"));
        Assert.Equal("dragon", hit.QuerySelector("mark")!.TextContent);
    }

    [Fact]
    public void When_only_the_other_list_has_hits_that_tab_is_shown()
    {
        var page = Open("?q=rider");

        page.WaitForAssertion(() => Assert.Contains("active", page.FindAll(".rl-subtab")[1].ClassList));
        Assert.Contains("Ada", Titles(page).Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void Typing_runs_the_search_after_a_pause_and_puts_it_in_the_address_without_adding_history_F103()
    {
        var page = Open();
        Assert.Contains("Type to search", page.Find(".rl-search-results").TextContent, StringComparison.Ordinal);

        page.Find("input.rl-search-box").Input("drag");

        page.WaitForAssertion(() => Assert.Equal(["Series Stormlight - Outline"], Titles(page)));
        Assert.EndsWith($"universe/{_universe.Id:D}/search?q=drag", Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal("drag", page.Find("input.rl-search-box").GetAttribute("value")); // typing isn't overwritten by the address catching up
    }

    [Fact]
    public void Nothing_found_says_so_and_how_to_look_further()
    {
        var page = Open("?q=wyvern");

        page.WaitForAssertion(() => Assert.Contains("Nothing found for “wyvern”", page.Find(".rl-search-results").TextContent, StringComparison.Ordinal));
        Assert.Contains("Older versions and deleted items", page.Find(".rl-search-results").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Unticking_a_list_removes_its_tab_and_is_kept_in_the_address()
    {
        var page = Open("?q=dragon");
        page.WaitForElement(".rl-hit");

        Check(page, "Documents", false);

        page.WaitForAssertion(() => Assert.Single(page.FindAll(".rl-subtab")));
        Assert.Contains("Names and descriptions", page.Find(".rl-subtab").TextContent, StringComparison.Ordinal);
        Assert.Contains("docs=false", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Older_versions_and_deleted_items_are_searched_only_when_asked_F605()
    {
        var documents = Get<DocumentService>();
        await documents.SaveAsync((await documents.GetAsync(_outline.NodeId))!.RevisionId, "<p>Nothing about that is left.</p>");
        var page = Open("?q=mountain");
        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".rl-hit")));

        Check(page, "Older versions and deleted items", true);

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".rl-subtab").Count));
        var older = page.Find(".rl-hit");
        Assert.Contains("Older version", older.TextContent, StringComparison.Ordinal);
        var history = (await documents.GetRevisionsAsync(_outline.NodeId))[^2]; // the one before the rewrite
        Assert.Equal(DocumentUrls.History(_universe.Id, _outline.NodeId, history.RevisionId), older.QuerySelector("a.rl-hit-link")!.GetAttribute("href"));
        Assert.Contains("all=true", Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_deleted_item_is_marked_and_has_no_link_to_open_F605()
    {
        await Get<NodeService>().DeleteAsync(_ada.RevisionId);
        var page = Open("?q=rider&all=true");

        page.WaitForElement(".rl-hit");

        var hit = page.Find(".rl-hit");
        Assert.Contains("Deleted", hit.TextContent, StringComparison.Ordinal);
        Assert.Empty(hit.QuerySelectorAll("a"));
    }

    [Fact]
    public void The_scope_is_chosen_by_type_and_a_planning_document_follows_its_owner_F601()
    {
        var page = Open("?q=dragon");
        page.WaitForElement(".rl-hit");
        page.Find(".rl-scope-toggle").Click();

        Check(page, "People", true);

        // Only people now: the series' document and its name are out, Ada is in.
        page.WaitForAssertion(() => Assert.EndsWith("search?q=dragon&scope=person", Navigation.Uri, StringComparison.Ordinal));
        page.WaitForAssertion(() => Assert.Contains("Ada", page.Find(".rl-search-results").TextContent, StringComparison.Ordinal));
        Assert.Contains("Documents (0)", page.FindAll(".rl-subtab")[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("People", page.Find(".rl-scope-toggle").TextContent, StringComparison.Ordinal);

        Check(page, "People", false);
        Check(page, "Series", true);

        page.WaitForAssertion(() => Assert.Contains("Documents (1)", page.FindAll(".rl-subtab")[0].TextContent, StringComparison.Ordinal));
        Assert.Equal(["Series Stormlight - Outline"], Titles(page));
    }

    [Fact]
    public void A_scoped_link_opens_with_the_scope_showing()
    {
        var page = Open("?q=dragon&scope=series");

        page.WaitForElement(".rl-hit");

        Assert.Contains("Series", page.Find(".rl-scope-toggle").TextContent, StringComparison.Ordinal);
        Assert.True(page.FindAll(".rl-search-group input").Single(i => i.ParentElement!.TextContent.Contains("Series", StringComparison.Ordinal)).HasAttribute("checked"));
    }

    [Fact]
    public async Task Show_more_loads_further_hits()
    {
        var nodes = Get<NodeService>();
        for (var i = 0; i < 104; i++)
        {
            await nodes.CreateAsync(_universe.RootNodeId, _types["place"], $"Dragon keep {i}");
        }

        var page = Open("?q=dragon&docs=false");
        page.WaitForElement(".rl-hit");
        Assert.Equal(SearchRequest.DefaultTake, page.FindAll(".rl-hit").Count);
        Assert.Contains("Showing the first 100 of 105", page.Find(".rl-search-results").TextContent, StringComparison.Ordinal);

        page.FindAll(".rl-search-results .rl-link-button").Single(b => b.TextContent.Contains("Show more", StringComparison.Ordinal)).Click();

        page.WaitForAssertion(() => Assert.Equal(105, page.FindAll(".rl-hit").Count));
    }

    [Fact]
    public void A_universe_that_doesnt_exist_says_so()
    {
        Navigation.NavigateTo($"universe/{Guid.CreateVersion7():D}/search?q=dragon");
        var page = Render<SearchPage>(p => p.Add(c => c.UniverseId, Guid.CreateVersion7()));

        page.WaitForAssertion(() => Assert.Contains("doesn't exist", page.Find(".rl-message").TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public void The_top_bar_has_a_search_button_that_goes_to_this_page()
    {
        var page = Open();

        var link = page.Find("a.rl-topbar-link");

        Assert.Equal($"universe/{_universe.Id:D}/search", link.GetAttribute("href"));
        Assert.Contains("active", link.ClassList);
    }
    [Fact]
    public void Each_hit_shows_where_it_sits_F602()
    {
        var page = Open("?q=dragon");
        page.WaitForElement(".rl-hit");

        var document = page.Find(".rl-hit-path");
        Assert.Equal(["Text Library", "›", "Series Stormlight"], document.Children.Select(c => c.TextContent.Trim()));
        Assert.Equal($"universe/{_universe.Id:D}/view/textLibrary", document.QuerySelector("a")!.GetAttribute("href"));

        Tab(page, "Names and descriptions");

        Assert.Equal("Reference Topics", page.Find(".rl-hit-path").TextContent.Trim());
    }

}
