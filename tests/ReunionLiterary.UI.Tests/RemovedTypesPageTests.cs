using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The nodes of removed (archived) types stay reachable, with their documents and links (A.12 "Decided in Phase 8 planning").</summary>
public sealed class RemovedTypesPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();

    public RemovedTypesPageTests()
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

    /// <summary>A Classic universe with a person who has a planning document and appears in a book; the Person type is then removed.</summary>
    private async Task<(UniverseSummary Universe, NodeSnapshot Person, NodeSnapshot Document)> RemovePersonTypeAsync()
    {
        var universes = Services.GetRequiredService<UniverseService>();
        var universe = await universes.CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var rows = await universes.GetStructureRowsAsync(universe.Id);
        var nodes = Services.GetRequiredService<NodeService>();
        var person = await nodes.CreateAsync(universe.RootNodeId, rows.NodeTypes.Single(t => t.Key == "person").Id, "Kaladin");
        await nodes.EditAsync(person.RevisionId, new NodeEdit("Kaladin", "A bridgeman", person.Tag));
        var document = await nodes.CreateAsync(person.NodeId, rows.NodeTypes.Single(t => t.Key == "planningDocument").Id, "Backstory");
        var series = await nodes.CreateAsync(universe.RootNodeId, rows.NodeTypes.Single(t => t.Key == "series").Id, "Stormlight");
        var book = await nodes.CreateAsync(series.NodeId, rows.NodeTypes.Single(t => t.Key == "book").Id, "Way of Kings");
        await Services.GetRequiredService<ReferenceService>().AddAsync(person.NodeId, book.NodeId, rows.ReferenceTypes.Single(t => t.Key == "appearsIn").Id);

        var structures = Services.GetRequiredService<StructureService>();
        var state = await structures.GetAsync(universe.Id);
        var draft = ReunionLiterary.UI.Model.StructureDraft.From(state.Structure);
        draft.RemoveType(draft.Type("person")!);
        await structures.ApplyAsync(universe.Id, draft.ToStructure(), state.Version);
        return (universe, person, document);
    }

    [Fact]
    public async Task A_universe_with_nothing_removed_has_no_removed_nodes_and_no_menu_item()
    {
        var universe = await Services.GetRequiredService<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Saga");

        var model = await Services.GetRequiredService<UniverseLoader>().LoadAsync(universe.Id);

        Assert.False(model.HasRemovedNodes);
        var page = Render<RemovedTypesPage>(p => p.Add(c => c.UniverseId, universe.Id));
        page.WaitForAssertion(() => Assert.Contains("No type has been removed", page.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_removed_types_nodes_are_listed_with_what_is_below_them_and_are_gone_from_the_views()
    {
        var (universe, person, document) = await RemovePersonTypeAsync();

        var model = await Services.GetRequiredService<UniverseLoader>().LoadAsync(universe.Id);

        var removed = model.RemovedNodes();
        Assert.Equal([person.NodeId, document.NodeId], removed.Select(r => r.Node.NodeId));
        Assert.Equal([0, 1], removed.Select(r => r.Depth));
        Assert.Equal([true, false], removed.Select(r => r.TypeRemoved));
        Assert.True(model.HasRemovedNodes);
        Assert.DoesNotContain(model.Views.SelectMany(v => model.TopLevelNodes(v)), n => n.NodeId == person.NodeId);
    }

    [Fact]
    public async Task Opening_a_removed_node_shows_its_description_documents_and_links()
    {
        var (universe, _, _) = await RemovePersonTypeAsync();
        var page = Render<RemovedTypesPage>(p => p.Add(c => c.UniverseId, universe.Id));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-removed='Kaladin']")));
        Assert.Contains("Person · removed", page.Find("[data-removed='Kaladin']").TextContent, StringComparison.Ordinal);

        page.Find("[data-removed='Kaladin'] button").Click();

        var detail = page.Find(".rl-removed-detail");
        Assert.Contains("A bridgeman", detail.TextContent, StringComparison.Ordinal);
        // the planning document under it is listed by name
        Assert.Contains("Backstory", detail.TextContent, StringComparison.Ordinal);
        Assert.Contains("Way of Kings", page.Find("[data-link='Way of Kings']").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_removed_node_can_be_moved_to_a_live_type_and_leaves_the_list()
    {
        var universes = Services.GetRequiredService<UniverseService>();
        var universe = await universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var structures = Services.GetRequiredService<StructureService>();
        var state = await structures.GetAsync(universe.Id);
        NodeTypeDefinition Type(string key) => new() { Key = key, Name = key, PluralName = key + "s", DefaultNewName = "New " + key, ViewKey = "main", SortOrder = 5, ColorHex = "#112233" };
        ChildRuleDefinition Rule(string child) => new() { ParentKey = "universe", ChildKey = child, ChildDisplay = ChildDisplay.Nested };
        await structures.ApplyAsync(
            universe.Id,
            state.Structure with { NodeTypes = [.. state.Structure.NodeTypes, Type("event"), Type("timelineEvent")], ChildRules = [.. state.Structure.ChildRules, Rule("event"), Rule("timelineEvent")] },
            state.Version);
        var rows = await universes.GetStructureRowsAsync(universe.Id);
        var nodes = Services.GetRequiredService<NodeService>();
        var siege = await nodes.CreateAsync(universe.RootNodeId, rows.NodeTypes.Single(t => t.Key == "event").Id, "Siege");
        state = await structures.GetAsync(universe.Id);
        var draft = ReunionLiterary.UI.Model.StructureDraft.From(state.Structure);
        draft.RemoveType(draft.Type("event")!);
        await structures.ApplyAsync(universe.Id, draft.ToStructure(), state.Version);

        var page = Render<RemovedTypesPage>(p => p.Add(c => c.UniverseId, universe.Id));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-removed='Siege']")));
        page.Find("[data-removed='Siege'] button").Click();
        page.Find("select[aria-label='New type']").Change(rows.NodeTypes.Single(t => t.Key == "timelineEvent").Id.ToString());
        page.Find(".rl-change-type button").Click();

        page.WaitForAssertion(() => Assert.Contains("is now a timelineEvent", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindAll("[data-removed='Siege']"));
        var live = await Services.GetRequiredService<SnapshotService>().GetUniverseNodesAsync(universe.Id, at: null);
        Assert.Equal(rows.NodeTypes.Single(t => t.Key == "timelineEvent").Id, live.Single(n => n.NodeId == siege.NodeId).NodeTypeId);
    }
}
