using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Dates on nodes (the type's <c>DateMode</c>): ISO 8601 text on the revision, kept but hidden when the type stops having dates.</summary>
public abstract class NodeDateTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : NodeDateTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : NodeDateTests(server);

    protected override bool UserIsServerAdmin => true;

    private sealed record Setup(Guid Universe, Guid Root, Guid Plain, Guid Point, Guid Period, Guid Other);

    /// <summary>Root holds Plain (no dates), Point (a date), Period (start and end) and Other (a period, for type changes).</summary>
    private async Task<Setup> CreateAsync()
    {
        var universe = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var state = await H.Structures.GetAsync(universe.Id);
        NodeTypeDefinition Type(string key, NodeDateMode mode) =>
            new() { Key = key, Name = key, PluralName = key + "s", DefaultNewName = "New " + key, ViewKey = "main", SortOrder = 5, ColorHex = "#112233", DateMode = mode };
        ChildRuleDefinition Rule(string child) => new() { ParentKey = "universe", ChildKey = child, ChildDisplay = ChildDisplay.Nested };
        await H.Structures.ApplyAsync(
            universe.Id,
            state.Structure with
            {
                NodeTypes = [.. state.Structure.NodeTypes, Type("plain", NodeDateMode.None), Type("point", NodeDateMode.Point), Type("period", NodeDateMode.Period), Type("other", NodeDateMode.Period)],
                ChildRules = [.. state.Structure.ChildRules, Rule("plain"), Rule("point"), Rule("period"), Rule("other")],
            },
            state.Version);
        var rows = await H.Universes.GetStructureRowsAsync(universe.Id);
        Guid T(string key) => rows.NodeTypes.Single(t => t.Key == key).Id;
        return new Setup(universe.Id, universe.RootNodeId, T("plain"), T("point"), T("period"), T("other"));
    }

    private static NodeEdit With(NodeSnapshot n, string? start, string? end) => new(n.Name, n.Description, n.Tag, start, end);

    [Fact]
    public async Task A_dated_node_keeps_its_dates_through_edits_that_name_none()
    {
        var s = await CreateAsync();
        var war = await H.Nodes.CreateAsync(s.Root, s.Period, "War");
        Assert.Equal(("", ""), (war.Start, war.End));

        war = await H.Nodes.EditAsync(war.RevisionId, With(war, "1204-03", "1210-11-02T08:30"));
        Assert.Equal(("1204-03", "1210-11-02T08:30"), (war.Start, war.End));

        war = await H.Nodes.EditAsync(war.RevisionId, new NodeEdit("The War", war.Description, war.Tag));
        var read = await H.Snapshots.GetNodeAsync(war.NodeId);
        Assert.Equal(("The War", "1204-03", "1210-11-02T08:30"), (read!.Name, read.Start, read.End));
    }

    [Fact]
    public async Task Dates_are_checked_against_the_type_A12()
    {
        var s = await CreateAsync();
        var plain = await H.Nodes.CreateAsync(s.Root, s.Plain, "Plain");
        var point = await H.Nodes.CreateAsync(s.Root, s.Point, "Battle");
        var war = await H.Nodes.CreateAsync(s.Root, s.Period, "War");

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(plain.RevisionId, With(plain, "1204", null)));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(point.RevisionId, With(point, "1204", "1205")));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(war.RevisionId, With(war, "", "1205")));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(war.RevisionId, With(war, "1210", "1204")));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(war.RevisionId, With(war, "12-04", null)));
        var ok = await H.Nodes.EditAsync(point.RevisionId, With(point, "1204-06-01", ""));
        Assert.Equal("1204-06-01", ok.Start);
    }

    [Fact]
    public async Task Dates_stay_stored_but_hidden_when_the_type_loses_them_and_return_when_it_gets_them_back()
    {
        var s = await CreateAsync();
        var war = await H.Nodes.CreateAsync(s.Root, s.Period, "War");
        war = await H.Nodes.EditAsync(war.RevisionId, With(war, "1204", "1210"));

        async Task SetModeAsync(NodeDateMode mode)
        {
            var state = await H.Structures.GetAsync(s.Universe);
            await H.Structures.ApplyAsync(
                s.Universe,
                state.Structure with { NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "period" ? t with { DateMode = mode } : t)] },
                state.Version);
        }

        await SetModeAsync(NodeDateMode.None);
        var edited = await H.Nodes.EditAsync(war.RevisionId, new NodeEdit("War II", "", war.Tag));
        Assert.Equal(("1204", "1210"), (edited.Start, edited.End));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(edited.RevisionId, With(edited, "1300", null)));

        await SetModeAsync(NodeDateMode.Period);
        var back = (await H.Snapshots.GetNodeAsync(war.NodeId))!;
        Assert.Equal(("1204", "1210"), (back.Start, back.End));
    }

    [Fact]
    public async Task Dates_travel_with_a_node_that_changes_type()
    {
        var s = await CreateAsync();
        var war = await H.Nodes.CreateAsync(s.Root, s.Period, "War");
        war = await H.Nodes.EditAsync(war.RevisionId, With(war, "1204", "1210"));

        var changed = await H.Nodes.ChangeTypeAsync(war.RevisionId, s.Other);

        Assert.Equal(("1204", "1210"), (changed.Start, changed.End));
    }

    [Fact]
    public async Task The_date_mode_is_part_of_the_structure_and_ordering_by_date_needs_dates()
    {
        var s = await CreateAsync();
        var state = await H.Structures.GetAsync(s.Universe);
        Assert.Equal(NodeDateMode.Period, state.Structure.NodeTypes.Single(t => t.Key == "period").DateMode);

        var bad = state.Structure with
        {
            ChildRules = [.. state.Structure.ChildRules.Select(r => r.ChildKey == "plain" ? r with { Ordering = ChildOrdering.ByDate } : r)],
        };
        Assert.Contains(StructureValidator.Validate(bad).Issues, i => i.Code == StructureValidator.Codes.OrderByDateWithoutDates);
        await AssertFailsAsync(DataErrorCode.InvalidStructure, () => H.Structures.ApplyAsync(s.Universe, bad, state.Version));
    }
}
