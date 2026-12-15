using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The structure editor on an existing universe (F-111.1, F-111.2, A.12), with bUnit on a real local database.</summary>
public sealed class UniverseStructurePageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();

    public UniverseStructurePageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync() => await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private StructureService Structures => Services.GetRequiredService<StructureService>();

    private async Task<UniverseSummary> CreateClassicAsync() =>
        await Services.GetRequiredService<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Saga");

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<UniverseStructurePage> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(text, StringComparison.Ordinal));

    private static void AddView(IRenderedComponent<UniverseStructurePage> page, string name)
    {
        page.Find("input[aria-label='New view name']").Input(name);
        Button(page, "Add view").Click();
    }

    [Fact]
    public async Task A_change_that_archives_nothing_is_saved_at_once_and_bumps_the_version()
    {
        var universe = await CreateClassicAsync();
        var before = await Structures.GetAsync(universe.Id);
        var page = Render<UniverseStructurePage>(p => p.Add(c => c.UniverseId, universe.Id));
        Assert.True(Button(page, "Save").HasAttribute("disabled")); // nothing changed yet

        AddView(page, "Event Timeline");
        Button(page, "Save").Click();

        page.WaitForAssertion(() => Assert.Contains("Saved.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll(".rl-confirm-plan"));
        var after = await Structures.GetAsync(universe.Id);
        Assert.Contains(after.Structure.Views, v => v.Key == "eventTimeline");
        Assert.Equal(before.Version + 1, after.Version);
    }

    [Fact]
    public async Task Removing_a_type_that_holds_nodes_asks_first_then_archives_it_and_keeps_the_nodes_A12()
    {
        var universe = await CreateClassicAsync();
        var rows = await Services.GetRequiredService<UniverseService>().GetStructureRowsAsync(universe.Id);
        var personType = rows.NodeTypes.Single(t => t.Key == "person").Id;
        var nodes = Services.GetRequiredService<NodeService>();
        await nodes.CreateAsync(universe.RootNodeId, personType, "Kaladin");
        await nodes.CreateAsync(universe.RootNodeId, personType, "Shallan");
        var page = Render<UniverseStructurePage>(p => p.Add(c => c.UniverseId, universe.Id));

        page.FindAll("[role=tab]").Single(t => t.TextContent == "Types").Click();
        page.Find("[data-type='person'] .rl-row-actions button:last-of-type").Click();
        page.Find("[data-type='person'] .rl-row-actions button:last-of-type").Click();
        Button(page, "Save").Click();

        // It asks, and nothing has changed yet.
        page.WaitForAssertion(() => Assert.Contains("holds 2 nodes", page.Find("[data-archived-type='person']").TextContent, StringComparison.Ordinal));
        Assert.Contains((await Structures.GetAsync(universe.Id)).Structure.NodeTypes, t => t.Key == "person");

        Button(page, "Archive and save").Click();

        page.WaitForAssertion(() => Assert.Contains("Saved.", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain((await Structures.GetAsync(universe.Id)).Structure.NodeTypes, t => t.Key == "person");
        var all = await Services.GetRequiredService<SnapshotService>().GetUniverseNodesAsync(universe.Id, null);
        Assert.Equal(2, all.Count(n => n.Name is "Kaladin" or "Shallan")); // the nodes are still there
    }

    [Fact]
    public async Task Cancelling_the_archive_confirm_leaves_the_universe_as_it_was()
    {
        var universe = await CreateClassicAsync();
        var page = Render<UniverseStructurePage>(p => p.Add(c => c.UniverseId, universe.Id));
        page.FindAll("[role=tab]").Single(t => t.TextContent == "Types").Click();
        page.Find("[data-type='person'] .rl-row-actions button:last-of-type").Click();
        page.Find("[data-type='person'] .rl-row-actions button:last-of-type").Click();
        Button(page, "Save").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-confirm-plan")));

        Button(page, "Cancel").Click();

        Assert.Empty(page.FindAll(".rl-confirm-plan"));
        Assert.Contains((await Structures.GetAsync(universe.Id)).Structure.NodeTypes, t => t.Key == "person");
    }

    [Fact]
    public async Task Saving_from_an_out_of_date_copy_tells_the_administrator_instead_of_overwriting_A12()
    {
        var universe = await CreateClassicAsync();
        var page = Render<UniverseStructurePage>(p => p.Add(c => c.UniverseId, universe.Id));
        var state = await Structures.GetAsync(universe.Id);
        await Structures.ApplyAsync(universe.Id, state.Structure, state.Version); // someone else saved meanwhile

        AddView(page, "Mine");
        Button(page, "Save").Click();

        page.WaitForAssertion(() => Assert.Contains("Someone else changed", page.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain((await Structures.GetAsync(universe.Id)).Structure.Views, v => v.Key == "mine");
    }

    [Fact]
    public async Task A_new_part_never_takes_the_key_of_an_archived_one()
    {
        var universe = await CreateClassicAsync();
        var state = await Structures.GetAsync(universe.Id);
        var draft = StructureDraft.From(state.Structure);
        draft.RemoveType(draft.Type("person")!);
        await Structures.ApplyAsync(universe.Id, draft.ToStructure(), state.Version);

        var again = await Structures.GetAsync(universe.Id);
        Assert.Contains("person", again.ArchivedKeys);
        var next = StructureDraft.From(again.Structure);
        next.ReservedKeys.UnionWith(again.ArchivedKeys);

        Assert.Equal("person2", next.AddType("Person").Key);
    }
}
