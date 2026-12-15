using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>
/// Radzen charts ask the browser for their size (<c>Radzen.createChart</c>) and fail on no answer. This answers with a fixed size and passes
/// every other call to bUnit's fake. The size type is internal to Radzen, so it's built by reflection.
/// </summary>
#pragma warning disable BL0016 // a test double that passes calls through; the caller handles failures
internal sealed class ChartSizingJs(IJSRuntime inner) : IJSRuntime
{
    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
    {
        if (identifier != "Radzen.createChart")
        {
            return inner.InvokeAsync<TValue>(identifier, cancellationToken, args);
        }

        var size = Activator.CreateInstance<TValue>()!;
        typeof(TValue).GetProperty("Width")!.SetValue(size, 800d);
        typeof(TValue).GetProperty("Height")!.SetValue(size, 320d);
        return ValueTask.FromResult(size);
    }
}

#pragma warning restore BL0016

/// <summary>The statistics page (F-80, F-18.1) with bUnit on a real local database.</summary>
public sealed class StatsPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Guid _book;

    private readonly List<(string Name, string ContentType, byte[] Data)> _files = [];

    public StatsPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IJSRuntime>(new ChartSizingJs(JSInterop.JSRuntime));
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
        Services.AddScoped<IFileSaver>(_ => new Saver(_files));
    }

    private sealed class Saver(List<(string Name, string ContentType, byte[] Data)> files) : IFileSaver
    {
        public Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
        {
            files.Add((fileName, contentType, data));
            return Task.FromResult($"Saved to {fileName}.");
        }
    }

    public async ValueTask InitializeAsync()
    {
        await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
        var universes = Get<UniverseService>();
        var nodes = Get<NodeService>();
        _universe = await universes.CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var types = (await universes.GetStructureRowsAsync(_universe.Id)).NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        var series = await nodes.CreateAsync(_universe.RootNodeId, types["series"], "Stormlight");
        var book = await nodes.CreateAsync(series.NodeId, types["book"], "Way of Kings");
        _book = book.NodeId;
        var chapter = await nodes.CreateAsync(book.NodeId, types["chapter"], "Prelude");
        var scene = await nodes.CreateAsync(chapter.NodeId, types["scene"], "Kalak");
        var text = (await Get<SnapshotService>().GetChildrenAsync(scene.NodeId)).Single();
        var document = (await Get<DocumentService>().GetAsync(text.NodeId))!;
        await Get<DocumentService>().SaveAsync(document.RevisionId, "<p>Kalak rounded a rock formation.</p>");
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    /// <summary>The page reads the element from the address, as it does in the app.</summary>
    private IRenderedComponent<StatsPage> OpenElement(Guid node)
    {
        Get<NavigationManager>().NavigateTo($"universe/{_universe.Id:D}/stats?node={node:D}");
        return Render<StatsPage>(p => p.Add(c => c.UniverseId, _universe.Id));
    }

    [Fact]
    public void The_universe_page_shows_totals_the_story_tree_and_the_assumptions_F80()
    {
        var page = Render<StatsPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-stats");

        Assert.Contains("Story text", page.Find(".rl-stats-cards").TextContent);
        Assert.Contains("5 words", page.Find(".rl-stats-cards").TextContent);
        var names = page.FindAll(".rl-stats-name").Select(n => n.TextContent);
        Assert.Contains(names, n => n.Contains("Stormlight") && n.Contains("Series"));
        Assert.Contains(names, n => n.Contains("Prelude"));
        Assert.Contains("A typical book is 100,000 words", page.Markup);
    }

    [Fact]
    public void An_element_shows_what_is_inside_it_F18()
    {
        var page = OpenElement(_book);
        page.WaitForElement(".rl-stats");

        Assert.Contains("Statistics: Way of Kings", page.Markup);
        Assert.Contains("Prelude", page.Find(".rl-stats-tree").TextContent);
        Assert.Contains("5 words", page.Find(".rl-stats-cards").TextContent);
    }

    [Fact]
    public void A_missing_element_is_explained_instead_of_failing()
    {
        var page = OpenElement(Guid.CreateVersion7());
        page.WaitForElement(".rl-message");

        Assert.Contains("That element doesn't exist", page.Markup);
    }

    [Fact]
    public async Task Export_daily_counts_saves_a_csv_of_the_universe_F81()
    {
        var page = Render<StatsPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-stats");

        await page.Find("button:contains('Export daily counts')").ClickAsync(new());

        page.WaitForAssertion(() => Assert.Contains("Saved to Saga daily counts.csv", page.Markup));
        var file = Assert.Single(_files);
        Assert.Equal("text/csv", file.ContentType);
        var csv = System.Text.Encoding.UTF8.GetString(file.Data).TrimStart('\uFEFF');
        Assert.StartsWith("Date,Story words,Plan words,Total words,Documents,", csv);
        Assert.Contains(",5,0,5,1,", csv);
    }

    [Fact]
    public async Task Export_daily_counts_of_an_element_has_a_column_per_child_F18_2()
    {
        var page = OpenElement(_book);
        page.WaitForElement(".rl-stats");

        await page.Find("button:contains('Export daily counts')").ClickAsync(new());

        page.WaitForAssertion(() => Assert.Single(_files));
        var csv = System.Text.Encoding.UTF8.GetString(_files[0].Data).TrimStart('\uFEFF');
        Assert.StartsWith("Date,Prelude,Documents of its own,Total story words", csv);
        Assert.Equal("Way of Kings daily counts.csv", _files[0].Name);
    }

    [Fact]
    public void The_universe_page_charts_the_daily_counts_F81()
    {
        var page = Render<StatsPage>(p => p.Add(c => c.UniverseId, _universe.Id));

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-daily-chart")));
        Assert.Contains("1 day with changes", page.Find(".rl-daily").TextContent);
        Assert.Contains("Words over time", page.Find(".rl-daily-chart").GetAttribute("aria-label"));
        Assert.Equal(2, page.FindAll(".rl-daily-chart").Count); // words, then documents and nodes
        Assert.Contains(page.FindAll(".rl-daily-picker label"), l => l.TextContent.Contains("Story words"));
    }

    [Fact]
    public void The_chart_can_show_words_added_per_day_F81()
    {
        var page = Render<StatsPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-daily-modes button")));

        page.FindAll(".rl-daily-modes button").Single(b => b.TextContent.Contains("Added per day")).Click();

        Assert.Equal("Words added per day", page.Find(".rl-daily-chart").GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Every_series_drawn_at_first_has_its_own_color()
    {
        var types = (await Get<UniverseService>().GetStructureRowsAsync(_universe.Id)).NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        for (var i = 1; i <= 16; i++)
        {
            // Every eighth chapter is the heaviest: those used to share a color.
            var chapter = await Get<NodeService>().CreateAsync(_book, types["chapter"], $"C{i}");
            var scene = await Get<NodeService>().CreateAsync(chapter.NodeId, types["scene"], "S");
            var text = (await Get<SnapshotService>().GetChildrenAsync(scene.NodeId)).Single();
            var words = string.Join(' ', Enumerable.Repeat("word", i % 8 == 0 ? 50 : i));
            await Get<DocumentService>().SaveAsync((await Get<DocumentService>().GetAsync(text.NodeId))!.RevisionId, $"<p>{words}</p>");
        }

        var page = OpenElement(_book);
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-daily-picker label")));

        var drawn = page.FindAll(".rl-daily-picker label").Where(l => l.QuerySelector("input")!.HasAttribute("checked"))
            .Select(l => l.QuerySelector(".rl-stats-dot")!.GetAttribute("style")).ToList();
        Assert.Equal(8, drawn.Count);
        Assert.Equal(8, drawn.Distinct().Count());
    }

    [Fact]
    public void An_element_page_charts_its_children_F18_2()
    {
        var page = OpenElement(_book);

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-daily-chart")));
        Assert.Single(page.FindAll(".rl-daily-chart")); // an element has words only
    }
}
