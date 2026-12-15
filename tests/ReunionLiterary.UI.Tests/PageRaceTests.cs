// Page races: SQLite finishes async calls synchronously, so these hold one access check (Gate) to stand in for a slow PostgreSQL query.
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>Access check that can hold the n-th next call, standing in for a slow PostgreSQL query.</summary>
public sealed class Gate : IUniverseAccess
{
    public int HoldNth { get; set; }

    public TaskCompletionSource? Held { get; private set; }

    public async ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default)
    {
        if (HoldNth > 0 && --HoldNth == 0)
        {
            Held = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await Held.Task;
        }
    }

    public ValueTask<UniverseRole> GetRoleAsync(Guid universeId, CancellationToken cancellationToken = default) => ValueTask.FromResult(UniverseRole.Owner);
}

public sealed class PageRaceTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private readonly Gate _gate = new();
    private UniverseSummary _u = default!;
    private Dictionary<string, Guid> _t = default!;
    public PageRaceTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<IUniverseAccess>(_gate);
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }
    public async ValueTask InitializeAsync()
    {
        await Get<AppStartup>().EnsureStartedAsync();
        _u = await Get<UniverseService>().CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        _t = (await Get<UniverseService>().GetStructureRowsAsync(_u.Id)).NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
    }
    public new async ValueTask DisposeAsync() { await base.DisposeAsync(); SqliteConnection.ClearAllPools(); LocalApp.DeleteFolder(_folder); }
    private T Get<T>() where T : notnull => Services.GetRequiredService<T>();
    private NavigationManager Nav => Get<NavigationManager>();

    private async Task<Guid> DocAsync(string name)
    {
        var s = await Get<NodeService>().CreateAsync(_u.RootNodeId, _t["series"], "Series " + name);
        var d = await Get<NodeService>().CreateAsync(s.NodeId, _t["planningDocument"], name);
        var saved = await Get<DocumentService>().SaveAsync((await Get<DocumentService>().GetAsync(d.NodeId))!.RevisionId, $"<p>saved {name}</p>");
        await Get<DocumentService>().AutoSaveAsync(saved.RevisionId, $"<p>draft {name}</p>");
        return d.NodeId;
    }

    [Fact]
    public async Task Choosing_a_second_draft_while_the_first_loads_shows_the_second_drafts_text_F90()
    {
        var a = await DocAsync("Alpha"); var b = await DocAsync("Beta");
        Nav.NavigateTo($"universe/{_u.Id:D}/drafts");
        var page = Render<DraftsPage>(p => p.Add(c => c.UniverseId, _u.Id));
        page.WaitForElement(".rl-drafts");
        _gate.HoldNth = 2; // Alpha's draft text is slow
        Nav.NavigateTo($"universe/{_u.Id:D}/drafts?node={a:D}");
        page.WaitForState(() => _gate.Held is not null);
        Nav.NavigateTo($"universe/{_u.Id:D}/drafts?node={b:D}");
        page.WaitForAssertion(() => Assert.Contains("draft Beta", page.Find("article[aria-label='The draft']").TextContent, StringComparison.Ordinal));
        _gate.Held!.SetResult();
        await Task.Delay(500);
        page.Render();
        Assert.Equal("Beta", page.Find(".rl-drafts-detail h2").TextContent);
        Assert.Contains("draft Beta", page.Find("article[aria-label='The draft']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arming_delete_on_one_draft_does_not_arm_it_for_the_next_F90()
    {
        var a = await DocAsync("Alpha"); var b = await DocAsync("Beta");
        Nav.NavigateTo($"universe/{_u.Id:D}/drafts?node={a:D}");
        var page = Render<DraftsPage>(p => p.Add(c => c.UniverseId, _u.Id));
        page.WaitForElement(".rl-drafts-actions");
        page.FindAll(".rl-drafts-actions .rz-button").Single(x => x.TextContent.Contains("Delete this draft", StringComparison.Ordinal)).Click();
        Nav.NavigateTo($"universe/{_u.Id:D}/drafts?node={b:D}");
        page.WaitForAssertion(() => Assert.Equal("Beta", page.Find(".rl-drafts-detail h2").TextContent));
        page.FindAll(".rl-drafts-actions .rz-button").Last(x => x.TextContent.Contains("delete", StringComparison.OrdinalIgnoreCase)).Click();
        await Task.Delay(500);
        Assert.NotNull(await Get<DocumentService>().GetAutoSaveAsync(b));
    }

    [Fact]
    public async Task Leaving_the_library_while_typing_does_not_pull_you_back_F92()
    {
        await DocAsync("Alpha");
        Nav.NavigateTo($"universe/{_u.Id:D}/library");
        var page = Render<LibraryPage>(p => p.Add(c => c.UniverseId, _u.Id));
        page.WaitForElement(".rl-library");
        page.Find(".rl-search-options input[type=search]").Input("alp");
        await DisposeComponentsAsync();
        Nav.NavigateTo("universe/elsewhere");
        await Task.Delay(1000);
        Assert.EndsWith("universe/elsewhere", Nav.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Search_shows_the_answer_to_the_last_question_F60()
    {
        await DocAsync("Alpha"); await DocAsync("Beta");
        Nav.NavigateTo($"universe/{_u.Id:D}/search");
        var page = Render<SearchPage>(p => p.Add(c => c.UniverseId, _u.Id));
        page.WaitForElement(".rl-search");
        _gate.HoldNth = 1;
        Nav.NavigateTo($"universe/{_u.Id:D}/search?q=alpha");
        page.WaitForState(() => _gate.Held is not null);
        Nav.NavigateTo($"universe/{_u.Id:D}/search?q=beta");
        page.WaitForAssertion(() => Assert.Contains("Beta", page.Find(".rl-hits").TextContent, StringComparison.Ordinal));
        _gate.Held!.SetResult();
        await Task.Delay(500);
        Assert.Contains("Beta", page.Find(".rl-hits").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsOf_shows_only_the_selected_items_documents_F108()
    {
        var sa = await Get<NodeService>().CreateAsync(_u.RootNodeId, _t["series"], "SA");
        foreach (var n in new[] { "One", "Two" })
        {
            var d = await Get<NodeService>().CreateAsync(sa.NodeId, _t["planningDocument"], n);
            await Get<DocumentService>().SaveAsync((await Get<DocumentService>().GetAsync(d.NodeId))!.RevisionId, $"<p>alpha text {n}</p>");
        }
        var b = await DocAsync("Beta");
        Nav.NavigateTo($"universe/{_u.Id:D}/as-of");
        var page = Render<AsOfPage>(p => p.Add(c => c.UniverseId, _u.Id));
        page.WaitForElement(".rl-asof");
        _gate.HoldNth = 1;
        Nav.NavigateTo($"universe/{_u.Id:D}/as-of?node={sa.NodeId:D}");
        page.WaitForState(() => _gate.Held is not null);
        Nav.NavigateTo($"universe/{_u.Id:D}/as-of?node={b:D}");
        page.WaitForAssertion(() => Assert.Contains("saved Beta", page.Find(".rl-asof-detail").TextContent, StringComparison.Ordinal));
        _gate.Held!.SetResult();
        await Task.Delay(500);
        page.Render();
        Assert.DoesNotContain("alpha text", page.Find(".rl-asof-detail").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AsOf_shows_the_state_of_the_time_it_names_F108()
    {
        var first = await DocAsync("Alpha");
        await Task.Delay(20);
        var t1 = (await Get<SnapshotService>().GetEditTimelineAsync(_u.Id))[^1];
        await Task.Delay(20);
        await DocAsync("Beta");
        Nav.NavigateTo($"universe/{_u.Id:D}/as-of");
        var page = Render<AsOfPage>(p => p.Add(c => c.UniverseId, _u.Id));
        page.WaitForElement(".rl-asof");
        var t0 = (await Get<SnapshotService>().GetEditTimelineAsync(_u.Id))[0];
        _gate.HoldNth = 1;
        Nav.NavigateTo(new Model.AsOfForm(t0, null, null).ToUrl(_u.Id));
        page.WaitForState(() => _gate.Held is not null);
        Nav.NavigateTo(new Model.AsOfForm(t1, null, null).ToUrl(_u.Id));
        page.WaitForAssertion(() => Assert.Contains("2 items", page.Find(".rl-asof-summary").TextContent, StringComparison.Ordinal));
        _gate.Held!.SetResult();
        await Task.Delay(800);
        Assert.Contains("Series Alpha", page.Find(".rl-asof-outline").TextContent, StringComparison.Ordinal);
    }
}
