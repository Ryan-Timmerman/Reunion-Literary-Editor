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

/// <summary>The time-travel page (F-108) with bUnit on a real local database: a past state, read-only, with its documents and links as they were.</summary>
public sealed class AsOfPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;
    private Dictionary<string, Guid> _referenceTypes = default!;

    public AsOfPageTests()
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
        _referenceTypes = structure.ReferenceTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    /// <summary>The latest change so far, after letting the clock move on so the next write has a later time.</summary>
    private async Task<DateTime> MarkAsync()
    {
        var last = (await Get<SnapshotService>().GetEditTimelineAsync(_universe.Id))[^1];
        await Task.Delay(5);
        return last;
    }

    [Fact]
    public async Task Quick_add_is_neither_offered_nor_answered_on_the_read_only_past_state_F108_4()
    {
        var nav = Services.GetRequiredService<NavigationManager>();
        Get<SessionState>().CurrentUniverse = _universe.Id;
        var quick = Render<Components.QuickActions>();

        // Control: on an ordinary page of the universe the request opens Quick add.
        nav.NavigateTo($"universe/{_universe.Id:D}/search");
        Get<SessionState>().RequestQuickAdd();
        quick.WaitForElement(".rl-quick");
        quick.Find(".rl-quick button[aria-label='Close'], .rl-quick .rl-modal-close, .rl-quick button").Click();
        quick.WaitForAssertion(() => Assert.Empty(quick.FindAll(".rl-quick")));

        var page = Open();
        Assert.Empty(page.FindAll("button[title^='Quick add']"));
        Assert.NotEmpty(page.FindAll("button[title^='Quick open']"));
        Get<SessionState>().RequestQuickAdd(); // Ctrl+Shift+K
        await Task.Delay(300);
        Assert.Empty(quick.FindAll(".rl-quick"));
    }

    private IRenderedComponent<AsOfPage> Open(DateTime? at = null, string? view = null, Guid? node = null)
    {
        var form = new AsOfForm(at, view, node);
        Services.GetRequiredService<NavigationManager>().NavigateTo(form.ToUrl(_universe.Id));
        var page = Render<AsOfPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-asof");
        return page;
    }

    private async Task<(NodeSnapshot Series, DateTime Early, DateTime Late)> SeriesWithRewrittenOutlineAsync()
    {
        var nodes = Get<NodeService>();
        var documents = Get<DocumentService>();
        var series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        var outline = await nodes.CreateAsync(series.NodeId, _types["planningDocument"], "Outline");
        await documents.SaveAsync((await documents.GetAsync(outline.NodeId))!.RevisionId, "<p>The old dragon sleeps beneath the mountain.</p>");
        var early = await MarkAsync();
        await documents.SaveAsync((await documents.GetAsync(outline.NodeId))!.RevisionId, "<p>Rewritten completely.</p>");
        var late = await MarkAsync();
        return (series, early, late);
    }

    private static string Summary(IRenderedComponent<AsOfPage> page) =>
        System.Text.RegularExpressions.Regex.Replace(page.Find(".rl-asof-summary").TextContent, "\\s+", " ");

    [Fact]
    public async Task An_earlier_time_shows_the_document_as_it_was_and_the_latest_shows_it_now_F108()
    {
        var (series, early, late) = await SeriesWithRewrittenOutlineAsync();

        var then = Open(early, "textLibrary", series.NodeId);
        Assert.Contains("The old dragon sleeps", then.Find(".rl-asof-document .rl-rendered").TextContent, StringComparison.Ordinal);
        Assert.Contains("7 words", then.Find(".rl-asof-document .rl-hit-meta").TextContent, StringComparison.Ordinal);

        var now = Open(late, "textLibrary", series.NodeId);
        Assert.Contains("Rewritten completely.", now.Find(".rl-asof-document .rl-rendered").TextContent, StringComparison.Ordinal);
        Assert.DoesNotContain("old dragon", now.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task It_is_obviously_a_read_only_historical_view_with_no_edit_controls_F1084()
    {
        var (series, early, _) = await SeriesWithRewrittenOutlineAsync();

        var page = Open(early, "textLibrary", series.NodeId);

        Assert.Contains("Historical view", page.Find(".rl-readonly-banner").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll(".rl-asof input[type=text], .rl-asof textarea, .rl-asof .rl-editor"));
        var history = page.Find(".rl-asof-document a");
        Assert.StartsWith($"universe/{_universe.Id:D}/document/", history.GetAttribute("href"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Something_deleted_later_is_there_at_an_earlier_time_and_says_so_F1081()
    {
        var nodes = Get<NodeService>();
        var ada = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var present = await MarkAsync();
        await nodes.DeleteAsync(ada.RevisionId);
        var gone = await MarkAsync();

        var before = Open(present, "referenceTopics");
        Assert.Contains("Ada", before.Find(".rl-asof-outline").TextContent, StringComparison.Ordinal);
        var selected = Open(present, "referenceTopics", ada.NodeId);
        Assert.Contains("It has been deleted since.", selected.Find(".rl-asof-detail").TextContent, StringComparison.Ordinal);

        var after = Open(gone, "referenceTopics");
        Assert.DoesNotContain("Ada", after.Find(".rl-asof-outline").TextContent, StringComparison.Ordinal);
        var missing = Open(gone, "referenceTopics", ada.NodeId);
        Assert.Contains("didn't exist yet", missing.Find(".rl-asof-detail").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Links_are_shown_as_they_were_F1081()
    {
        var nodes = Get<NodeService>();
        var ada = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Saga");
        var book = await nodes.CreateAsync(series.NodeId, _types["book"], "Oathbringer");
        var reference = await Get<ReferenceService>().AddAsync(ada.NodeId, book.NodeId, _referenceTypes["appearsIn"]);
        var linked = await MarkAsync();
        await Get<ReferenceService>().RemoveAsync(reference.Id);
        var unlinked = await MarkAsync();

        var then = Open(linked, "referenceTopics", ada.NodeId);
        var link = then.Find(".rl-asof-links li");
        Assert.Contains("Oathbringer", link.TextContent, StringComparison.Ordinal);
        Assert.Equal(new AsOfForm(linked, "textLibrary", book.NodeId).ToUrl(_universe.Id), link.QuerySelector("a")!.GetAttribute("href"));

        var later = Open(unlinked, "referenceTopics", ada.NodeId);
        Assert.Empty(later.FindAll(".rl-asof-links"));
    }

    [Fact]
    public async Task The_date_box_and_the_times_use_the_sessions_zone_not_the_servers_F108()
    {
        var timeline = await Get<SnapshotService>().GetEditTimelineAsync(_universe.Id);
        var tokyo = ViewerTimeZones.Find("Asia/Tokyo")!;
        var newYork = ViewerTimeZones.Find("America/New_York")!;

        Get<SessionState>().SetSavedTimeZone("Asia/Tokyo");
        var inTokyo = Open(timeline[^1]);
        Assert.Equal(AsOfForm.ToLocalInput(timeline[^1], tokyo), inTokyo.Find("input[type=datetime-local]").GetAttribute("value"));

        // Another person (a second circuit has its own SessionState) reads the same moment on their own clock.
        Get<SessionState>().SetSavedTimeZone("America/New_York");
        var inNewYork = Open(timeline[^1]);
        Assert.Equal(AsOfForm.ToLocalInput(timeline[^1], newYork), inNewYork.Find("input[type=datetime-local]").GetAttribute("value"));
        Assert.NotEqual(inTokyo.Find("input[type=datetime-local]").GetAttribute("value"), inNewYork.Find("input[type=datetime-local]").GetAttribute("value"));

        // Typing a time means that time on the viewer's clock.
        inNewYork.Find("input[type=datetime-local]").Change("2026-12-14T09:15");
        var expected = new AsOfForm(AsOfForm.FromLocalInput("2026-12-14T09:15", newYork), null, null).ToUrl(_universe.Id);
        Assert.EndsWith(expected, Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_arrows_step_between_changes_and_stop_at_the_ends_F1082()
    {
        var (_, early, late) = await SeriesWithRewrittenOutlineAsync();
        var timeline = await Get<SnapshotService>().GetEditTimelineAsync(_universe.Id);

        var atLate = Open(late);
        var previous = atLate.FindAll("a.rl-asof-step").Single(a => a.TextContent.Contains("Earlier", StringComparison.Ordinal));
        Assert.Equal(new AsOfForm(timeline[^2], null, null).ToUrl(_universe.Id), previous.GetAttribute("href"));
        Assert.Contains("Later change", atLate.Find("span.rl-asof-step.disabled").TextContent, StringComparison.Ordinal);

        var atFirst = Open(timeline[0]);
        Assert.Contains("Earlier change", atFirst.Find("span.rl-asof-step.disabled").TextContent, StringComparison.Ordinal);
        Assert.NotEqual(early, late);
    }

    [Fact]
    public async Task A_time_before_anything_existed_shows_the_start_and_says_so_F108()
    {
        await SeriesWithRewrittenOutlineAsync();
        var first = (await Get<SnapshotService>().GetEditTimelineAsync(_universe.Id))[0];

        var page = Open(first.AddDays(-30));

        Assert.Contains("Nothing existed before", page.Find(".rl-asof .rl-hint").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_summary_counts_what_existed_then_F1083()
    {
        var (_, early, late) = await SeriesWithRewrittenOutlineAsync();

        var then = Summary(Open(early)); // read before opening the next: pages share one address
        var now = Summary(Open(late));

        Assert.Contains("7 words in documents", then, StringComparison.Ordinal);
        Assert.Contains("2 words in documents", now, StringComparison.Ordinal);
        Assert.Contains("2 items", then, StringComparison.Ordinal); // the series and its planning document
    }

    [Fact]
    public async Task The_tools_menu_opens_it()
    {
        await SeriesWithRewrittenOutlineAsync();
        var page = Open();

        page.Find("button.rl-topbar-link[aria-label=Tools]").Click();

        Assert.Contains(page.FindAll(".rl-tools-items a"), a => a.GetAttribute("href") == $"universe/{_universe.Id:D}/as-of");
    }

    [Fact]
    public void A_universe_that_doesnt_exist_says_so()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"universe/{Guid.CreateVersion7():D}/as-of");
        var page = Render<AsOfPage>(p => p.Add(c => c.UniverseId, Guid.CreateVersion7()));

        page.WaitForAssertion(() => Assert.Contains("doesn't exist", page.Find(".rl-message").TextContent, StringComparison.Ordinal));
    }
}
