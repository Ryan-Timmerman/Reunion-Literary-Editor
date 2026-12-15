using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The delete log page (F-91, W-10) with bUnit on a real local database.</summary>
public sealed class DeleteLogPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;

    public DeleteLogPageTests()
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

    private async Task<NodeSnapshot> DeletedAsync(Guid parent, string type, string name)
    {
        var node = await Get<NodeService>().CreateAsync(parent, _types[type], name);
        await Get<NodeService>().DeleteAsync(node.RevisionId);
        return node;
    }

    private IRenderedComponent<DeleteLogPage> Open()
    {
        var page = Render<DeleteLogPage>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement(".rl-deletelog");
        return page;
    }

    private static string[] Names(IRenderedComponent<DeleteLogPage> page) =>
        [.. page.FindAll(".rl-deleted-row .rl-hit-name").Select(n => n.TextContent.Trim())];

    [Fact]
    public async Task Each_delete_is_one_entry_with_its_type_place_and_author_F91()
    {
        var series = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        await DeletedAsync(series.NodeId, "book", "Oathbringer");
        await DeletedAsync(_universe.RootNodeId, "person", "Ada");

        var page = Open();

        Assert.Equal(["Ada", "Oathbringer"], Names(page)); // newest first
        var book = page.FindAll(".rl-deleted-row")[1];
        Assert.Contains("Book", book.QuerySelector(".rl-hit-type")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("Was in:", book.QuerySelector(".rl-hit-path")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("Stormlight", book.QuerySelector(".rl-hit-path")!.TextContent, StringComparison.Ordinal);
        Assert.Contains("Deleted", book.QuerySelector(".rl-hit-meta")!.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_went_with_an_entry_can_be_shown_F91()
    {
        var book = await Get<NodeService>().CreateAsync((await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["series"], "S")).NodeId, _types["book"], "Book");
        await Get<NodeService>().CreateAsync(book.NodeId, _types["chapter"], "Prologue");
        await Get<NodeService>().DeleteAsync(book.RevisionId);
        var page = Open();
        Assert.Empty(page.FindAll(".rl-deleted-items"));

        page.Find(".rl-deleted-row .rl-link-button").Click();

        Assert.Equal(["Chapter Prologue"], page.FindAll(".rl-deleted-items li").Select(li => li.TextContent.Trim()));
    }

    [Fact]
    public async Task Restore_brings_the_entry_back_and_it_leaves_the_list_W10()
    {
        var ada = await DeletedAsync(_universe.RootNodeId, "person", "Ada");
        var page = Open();

        page.Find(".rl-deleted-row .rz-button").Click();

        page.WaitForAssertion(() => Assert.Contains("Restored “Ada”", page.Find(".rl-message-done").TextContent, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".rl-deleted-row"));
        Assert.False((await Get<SnapshotService>().GetNodeAsync(ada.NodeId))!.IsDeleted);

        page.Find(".rl-deletelog input[type=checkbox]").Change(true);

        Assert.Equal(["Ada"], Names(page));
        Assert.Contains("Restored", page.Find(".rl-deleted-row").TextContent, StringComparison.Ordinal);
        Assert.Contains("Show it in the list", page.Find(".rl-deleted-row").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll(".rl-deleted-row .rz-button"));
    }

    [Fact]
    public async Task An_entry_inside_a_deleted_parent_has_no_button_and_says_why_W10()
    {
        var series = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["series"], "Saga");
        var book = await Get<NodeService>().CreateAsync(series.NodeId, _types["book"], "Book");
        var chapter = await Get<NodeService>().CreateAsync(book.NodeId, _types["chapter"], "Lost chapter");
        await Get<NodeService>().DeleteAsync(chapter.RevisionId);
        await Get<NodeService>().DeleteAsync((await Get<SnapshotService>().GetNodeAsync(book.NodeId))!.RevisionId);

        var page = Open();

        var lost = page.FindAll(".rl-deleted-row").Single(r => r.TextContent.Contains("Lost chapter", StringComparison.Ordinal));
        Assert.Empty(lost.QuerySelectorAll(".rz-button"));
        Assert.Contains("It was inside “Book”, which is deleted. Restore that first.", lost.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_log_says_nothing_was_deleted()
    {
        var page = Open();

        Assert.Contains("Nothing has been deleted in this universe.", page.Find(".rl-deletelog").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tools_menu_opens_the_delete_log()
    {
        var page = Open();

        page.Find("button.rl-topbar-link[aria-label=Tools]").Click();

        Assert.Contains(page.FindAll(".rl-tools-items a"), a => a.GetAttribute("href") == $"universe/{_universe.Id:D}/delete-log");
    }

    [Fact]
    public void A_universe_that_doesnt_exist_says_so()
    {
        var page = Render<DeleteLogPage>(p => p.Add(c => c.UniverseId, Guid.CreateVersion7()));

        page.WaitForAssertion(() => Assert.Contains("doesn't exist", page.Find(".rl-message").TextContent, StringComparison.Ordinal));
    }
}
