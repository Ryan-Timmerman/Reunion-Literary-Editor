using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Fixes from the adversarial review of Phase 8: type changes, moves, links, templates and structure plans.</summary>
public abstract class Phase8ReviewTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : Phase8ReviewTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : Phase8ReviewTests(server);

    protected override bool UserIsServerAdmin => true;

    private sealed record Setup(Guid Universe, Guid Root, Guid Event, Guid Moment, Guid Person, Guid Era, Guid Scene, Guid Knows);

    /// <summary>
    /// Root holds Event, Moment, Person and Era; an Era holds Event; an Event holds any number of Scenes, a Moment exactly one.
    /// "knows" has no rules at all.
    /// </summary>
    private async Task<Setup> CreateAsync()
    {
        var universe = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var state = await H.Structures.GetAsync(universe.Id);
        NodeTypeDefinition Type(string key) =>
            new() { Key = key, Name = key, PluralName = key + "s", DefaultNewName = "New " + key, ViewKey = key == "scene" ? null : "main", SortOrder = 5, ColorHex = "#112233" };
        ChildRuleDefinition Rule(string parent, string child, int min = 0, int? max = null) =>
            new() { ParentKey = parent, ChildKey = child, ChildDisplay = ChildDisplay.Nested, Min = min, Max = max };
        var structure = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes, Type("event"), Type("moment"), Type("person"), Type("era"), Type("scene")],
            ChildRules =
            [
                .. state.Structure.ChildRules,
                Rule("universe", "event"), Rule("universe", "moment"), Rule("universe", "person"), Rule("universe", "era"),
                Rule("era", "event"), Rule("event", "scene"), Rule("moment", "scene", min: 1, max: 1),
            ],
            ReferenceTypes = [.. state.Structure.ReferenceTypes, new ReferenceTypeDefinition { Key = "knows", Name = "knows", ForwardLabel = "knows", ReverseLabel = "known by" }],
        };
        await H.Structures.ApplyAsync(universe.Id, structure, state.Version);
        var rows = await H.Universes.GetStructureRowsAsync(universe.Id);
        Guid T(string key) => rows.NodeTypes.Single(t => t.Key == key).Id;
        return new Setup(universe.Id, universe.RootNodeId, T("event"), T("moment"), T("person"), T("era"), T("scene"), rows.ReferenceTypes.Single(t => t.Key == "knows").Id);
    }

    [Fact]
    public async Task A_type_change_respects_the_new_types_child_limits_A12()
    {
        var s = await CreateAsync();
        var crowded = await H.Nodes.CreateAsync(s.Root, s.Event, "Crowded");
        await H.Nodes.CreateAsync(crowded.NodeId, s.Scene, "One");
        await H.Nodes.CreateAsync(crowded.NodeId, s.Scene, "Two");
        var empty = await H.Nodes.CreateAsync(s.Root, s.Event, "Empty");
        var fine = await H.Nodes.CreateAsync(s.Root, s.Event, "Fine");
        await H.Nodes.CreateAsync(fine.NodeId, s.Scene, "Only");

        // A Moment holds exactly one Scene.
        await AssertFailsAsync(DataErrorCode.TooManyChildren, () => H.Nodes.ChangeTypeAsync(crowded.RevisionId, s.Moment));
        await AssertFailsAsync(DataErrorCode.TooFewChildren, () => H.Nodes.ChangeTypeAsync(empty.RevisionId, s.Moment));
        Assert.Equal(s.Moment, (await H.Nodes.ChangeTypeAsync(fine.RevisionId, s.Moment)).NodeTypeId);
    }

    [Fact]
    public async Task Links_of_a_type_with_no_rules_and_of_an_archived_type_dont_block_a_type_change()
    {
        var s = await CreateAsync();
        var person = await H.Nodes.CreateAsync(s.Root, s.Person, "Kaladin");
        var node = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        await H.Nodes.CreateAsync(node.NodeId, s.Scene, "Breach");
        await H.References.AddAsync(node.NodeId, person.NodeId, s.Knows); // no rules: any pair

        var changed = await H.Nodes.ChangeTypeAsync(node.RevisionId, s.Moment);

        Assert.Equal(s.Moment, changed.NodeTypeId);

        // The same after the link type is removed: its links allow nothing new but don't hold a node in place.
        var state = await H.Structures.GetAsync(s.Universe);
        await H.Structures.ApplyAsync(s.Universe, state.Structure with { ReferenceTypes = [.. state.Structure.ReferenceTypes.Where(t => t.Key != "knows")] }, state.Version);
        Assert.Equal(s.Event, (await H.Nodes.ChangeTypeAsync(changed.RevisionId, s.Event)).NodeTypeId);
    }

    [Fact]
    public async Task A_node_whose_type_and_parent_type_were_both_removed_can_change_type_and_parent_together_A12()
    {
        var s = await CreateAsync();
        var era = await H.Nodes.CreateAsync(s.Root, s.Era, "Old age");
        var siege = await H.Nodes.CreateAsync(era.NodeId, s.Event, "Siege");
        var state = await H.Structures.GetAsync(s.Universe);
        await H.Structures.ApplyAsync(s.Universe, state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Where(t => t.Key is not ("era" or "event"))],
            ChildRules = [.. state.Structure.ChildRules.Where(r => r.ParentKey is not ("era" or "event") && r.ChildKey is not ("era" or "event"))],
        }, state.Version);
        siege = (await H.Snapshots.GetUniverseNodesAsync(s.Universe, at: null)).Single(n => n.NodeId == siege.NodeId);

        // Neither a type change alone nor a move alone is possible: the old parent's rules are gone.
        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.ChangeTypeAsync(siege.RevisionId, s.Person));
        var changed = await H.Nodes.ChangeTypeAsync(siege.RevisionId, s.Person, newParentNodeId: s.Root);

        Assert.Equal((s.Person, s.Root), (changed.NodeTypeId, changed.ParentNodeId));
        var oldEra = (await H.Snapshots.GetUniverseNodesAsync(s.Universe, at: null)).Single(n => n.NodeId == era.NodeId);
        Assert.Equal(s.Person, (await H.Nodes.ChangeTypeAsync(oldEra.RevisionId, s.Person)).NodeTypeId);
    }

    [Fact]
    public async Task A_node_can_be_reordered_under_a_parent_whose_rule_was_archived_since_A12()
    {
        var s = await CreateAsync();
        var siege = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        var first = await H.Nodes.CreateAsync(siege.NodeId, s.Scene, "First");
        var second = await H.Nodes.CreateAsync(siege.NodeId, s.Scene, "Second");
        var state = await H.Structures.GetAsync(s.Universe);
        await H.Structures.ApplyAsync(s.Universe, state.Structure with
        {
            ChildRules = [.. state.Structure.ChildRules.Where(r => !(r.ParentKey == "event" && r.ChildKey == "scene"))],
        }, state.Version);

        var moved = await H.Nodes.MoveAsync(second.RevisionId, siege.NodeId, NodePosition.Before(first.NodeId));

        Assert.Equal(siege.NodeId, moved.ParentNodeId);
        // Putting it somewhere new still needs a live rule.
        var other = await H.Nodes.CreateAsync(s.Root, s.Event, "Other");
        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.MoveAsync(moved.RevisionId, other.NodeId));
    }

    [Fact]
    public async Task Two_saves_of_a_template_from_the_same_version_cannot_both_win_A12()
    {
        var created = await H.Templates.CreateAsync("Mine", "", BuiltInTemplates.Blank.Structure);

        var results = await Task.WhenAll(
            Try(() => H.Templates.UpdateAsync(created.Id, "One", "", created.Structure, created.UpdatedAt)),
            Try(() => H.Templates.UpdateAsync(created.Id, "Two", "", created.Structure, created.UpdatedAt)));

        Assert.Equal(1, results.Count(r => r is null));
        Assert.Equal([DataErrorCode.Conflict], results.Where(r => r is not null).Select(r => r!.Value));
    }

    private static async Task<DataErrorCode?> Try(Func<Task> action)
    {
        try
        {
            await Task.Run(action);
            return null;
        }
        catch (DataException ex)
        {
            return ex.Code;
        }
    }

    [Fact]
    public async Task A_type_taken_out_of_its_view_is_planned_with_the_top_level_nodes_it_hides_A12()
    {
        var s = await CreateAsync();
        await H.Nodes.CreateAsync(s.Root, s.Person, "Kaladin");
        var siege = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        await H.Nodes.CreateAsync(siege.NodeId, s.Scene, "Breach");
        var state = await H.Structures.GetAsync(s.Universe);

        var plan = await H.Structures.PlanAsync(s.Universe, state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "person" ? t with { ViewKey = null } : t)],
        });

        var item = Assert.Single(plan.Unreached);
        Assert.Equal(("person", 1), (item.Key, item.Count));
        Assert.True(plan.ArchivesAnything);
        Assert.True(plan.TouchesContent);
        Assert.Empty((await H.Structures.PlanAsync(s.Universe, state.Structure)).Unreached);
    }

    [Fact]
    public async Task A_type_that_can_only_sit_under_itself_is_unreachable_A12()
    {
        var universe = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var state = await H.Structures.GetAsync(universe.Id);
        var loop = new NodeTypeDefinition { Key = "loop", Name = "Loop", PluralName = "Loops", DefaultNewName = "New loop", ColorHex = "#112233" };
        var structure = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes, loop],
            ChildRules = [.. state.Structure.ChildRules, new ChildRuleDefinition { ParentKey = "loop", ChildKey = "loop" }],
        };

        Assert.Contains(structure.Validate().Errors, e => e.Code == StructureValidator.Codes.Unreachable);
    }

    [Fact]
    public void A_huge_automatic_minimum_is_refused_A12()
    {
        var blank = BuiltInTemplates.Blank.Structure;
        var thing = new NodeTypeDefinition { Key = "thing", Name = "Thing", PluralName = "Things", DefaultNewName = "New thing", ViewKey = blank.Views[0].Key, ColorHex = "#112233" };
        var root = blank.NodeTypes.Single(t => t.SystemKey == UniverseStructure.UniverseSystemKey).Key;
        var structure = blank with
        {
            NodeTypes = [.. blank.NodeTypes, thing],
            ChildRules = [.. blank.ChildRules, new ChildRuleDefinition { ParentKey = root, ChildKey = "thing", Min = 5_000_000, AutoCreate = true }],
        };

        Assert.Contains(structure.Validate().Errors, e => e.Code == StructureValidator.Codes.AutoCreateSize);
    }

    [Fact]
    public void The_node_date_mode_is_written_as_text_and_a_number_still_reads()
    {
        var node = BuiltInTemplates.Blank.Structure.NodeTypes[0] with { DateMode = NodeDateMode.Period };
        var json = StructureJson.Serialize(BuiltInTemplates.Blank.Structure with { NodeTypes = [node, .. BuiltInTemplates.Blank.Structure.NodeTypes.Skip(1)] });

        Assert.Contains("\"dateMode\": \"period\"", json, StringComparison.Ordinal);
        Assert.Equal(NodeDateMode.Period, StructureJson.Deserialize(json.Replace("\"period\"", "2", StringComparison.Ordinal)).NodeTypes[0].DateMode);
    }
}
