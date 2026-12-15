using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>Dated node types: ordering "by date" (ISO text, undated last) and what the side panel's editor sends.</summary>
public sealed class NodeDateUiTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();

    public NodeDateUiTests()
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

    [Fact]
    public async Task A_timeline_lists_dated_nodes_in_ISO_order_with_undated_ones_last()
    {
        var universes = Services.GetRequiredService<UniverseService>();
        var universe = await universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var structures = Services.GetRequiredService<StructureService>();
        var state = await structures.GetAsync(universe.Id);
        await structures.ApplyAsync(
            universe.Id,
            state.Structure with
            {
                NodeTypes = [.. state.Structure.NodeTypes, new NodeTypeDefinition { Key = "event", Name = "Event", PluralName = "Events", DefaultNewName = "New Event", ViewKey = "main", SortOrder = 5, ColorHex = "#112233", DateMode = NodeDateMode.Point }],
                ChildRules = [.. state.Structure.ChildRules, new ChildRuleDefinition { ParentKey = "universe", ChildKey = "event", ChildDisplay = ChildDisplay.Nested, Ordering = ChildOrdering.ByDate }],
            },
            state.Version);
        var rows = await universes.GetStructureRowsAsync(universe.Id);
        var type = rows.NodeTypes.Single(t => t.Key == "event").Id;
        var nodes = Services.GetRequiredService<NodeService>();
        foreach (var (name, date) in new[] { ("Undated", ""), ("Late", "1210-11-02T08:30"), ("Year only", "1204"), ("Early", "1204-03"), ("Same day, no time", "1210-11-02") })
        {
            var node = await nodes.CreateAsync(universe.RootNodeId, type, name);
            if (date.Length > 0)
            {
                await nodes.EditAsync(node.RevisionId, new NodeEdit(name, "", node.Tag, date, ""));
            }
        }

        var model = await Services.GetRequiredService<UniverseLoader>().LoadAsync(universe.Id);

        var names = model.TopLevelNodes(model.Views.Single()).Select(n => n.Name);
        Assert.Equal(["Year only", "Early", "Same day, no time", "Late", "Undated"], names);
    }

    [Fact]
    public async Task A_drop_among_date_ordered_siblings_says_why_nothing_moved_and_undated_nodes_are_marked_F13()
    {
        var universes = Services.GetRequiredService<UniverseService>();
        var universe = await universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var structures = Services.GetRequiredService<StructureService>();
        var state = await structures.GetAsync(universe.Id);
        await structures.ApplyAsync(
            universe.Id,
            state.Structure with
            {
                NodeTypes = [.. state.Structure.NodeTypes, new NodeTypeDefinition { Key = "event", Name = "Event", PluralName = "Events", DefaultNewName = "New Event", ViewKey = "main", SortOrder = 5, ColorHex = "#112233", DateMode = NodeDateMode.Point }],
                ChildRules = [.. state.Structure.ChildRules, new ChildRuleDefinition { ParentKey = "universe", ChildKey = "event", ChildDisplay = ChildDisplay.Nested, Ordering = ChildOrdering.ByDate }],
            },
            state.Version);
        var rows = await universes.GetStructureRowsAsync(universe.Id);
        var type = rows.NodeTypes.Single(t => t.Key == "event").Id;
        var nodes = Services.GetRequiredService<NodeService>();
        var early = await nodes.CreateAsync(universe.RootNodeId, type, "Early");
        await nodes.EditAsync(early.RevisionId, new NodeEdit("Early", "", early.Tag, "1204", ""));
        await nodes.CreateAsync(universe.RootNodeId, type, "Undated");

        var model = await Services.GetRequiredService<UniverseLoader>().LoadAsync(universe.Id);
        var shown = model.TopLevelNodes(model.Views.Single());
        var dated = shown.Single(n => n.Name == "Early");
        var undated = shown.Single(n => n.Name == "Undated");

        Assert.Null(model.MoveFor(undated, dated, DropPosition.Before));
        Assert.Contains("ordered by date", model.DropRefusal(undated, dated, DropPosition.Before), StringComparison.Ordinal);
        Assert.Contains("Give it a date", model.DropRefusal(undated, dated, DropPosition.Before), StringComparison.Ordinal);
        Assert.Contains("Change the date", model.DropRefusal(dated, undated, DropPosition.After), StringComparison.Ordinal);
        Assert.True(model.IsUndatedInDateOrder(undated));
        Assert.False(model.IsUndatedInDateOrder(dated));
    }

    [Fact]
    public void The_editor_names_dates_only_for_a_type_that_has_them()
    {
        var node = new NodeSnapshot(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "War", "", Tag.Default, "m", false, Guid.CreateVersion7(), DateTime.UtcNow, null, Guid.CreateVersion7(), "1204", "1210");
        var editor = new NodeEditor();
        editor.Load(node);
        Assert.False(editor.IsDirty);

        Assert.Null(editor.ToEdit().Start); // no dates on this type: the hidden ones are kept, not sent

        editor.DateMode = NodeDateMode.Point;
        editor.Start = "1300";
        editor.End = "1310";
        Assert.True(editor.IsDirty);
        Assert.Equal(("1300", (string?)null), (editor.ToEdit().Start, editor.ToEdit().End)); // a point names no end: one it had stays, hidden

        editor.DateMode = NodeDateMode.Period;
        Assert.Equal(("1300", "1310"), (editor.ToEdit().Start, editor.ToEdit().End));
    }
}
