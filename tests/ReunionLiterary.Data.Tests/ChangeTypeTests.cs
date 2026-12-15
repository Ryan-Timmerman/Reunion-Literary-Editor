using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Changing a node's type (A.4 "Change type"): how a universe's nodes move to a new type after a restructure.</summary>
public abstract class ChangeTypeTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ChangeTypeTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ChangeTypeTests(server);

    protected override bool UserIsServerAdmin => true;

    private sealed record Setup(Guid Universe, Guid Root, Guid Event, Guid Moment, Guid Person, Guid Doc, Guid Scene, Guid Mentions);

    /// <summary>
    /// Root holds Event, Moment (a second event-like type, no children) and Person; an Event may hold Scene; a Moment may not. A Doc type
    /// has a document. "mentions" links Event to Person only.
    /// </summary>
    private async Task<Setup> CreateAsync()
    {
        var universe = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Saga");
        var state = await H.Structures.GetAsync(universe.Id);
        NodeTypeDefinition Type(string key, bool document = false) =>
            new() { Key = key, Name = key, PluralName = key + "s", DefaultNewName = "New " + key, ViewKey = key == "scene" ? null : "main", SortOrder = 5, ColorHex = "#112233", HasDocument = document };
        ChildRuleDefinition Rule(string parent, string child) => new() { ParentKey = parent, ChildKey = child, ChildDisplay = ChildDisplay.Nested };
        var structure = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes, Type("event"), Type("moment"), Type("person"), Type("doc", document: true), Type("scene")],
            ChildRules = [.. state.Structure.ChildRules, Rule("universe", "event"), Rule("universe", "moment"), Rule("universe", "person"), Rule("event", "scene"), Rule("universe", "doc")],
            ReferenceTypes = [.. state.Structure.ReferenceTypes, new ReferenceTypeDefinition { Key = "mentions", Name = "mentions", ForwardLabel = "mentions", ReverseLabel = "mentioned by" }],
            ReferenceRules = [.. state.Structure.ReferenceRules, new ReferenceRuleDefinition { ReferenceTypeKey = "mentions", SourceTypeKey = "event", TargetTypeKey = "person" }],
        };
        await H.Structures.ApplyAsync(universe.Id, structure, state.Version);
        var rows = await H.Universes.GetStructureRowsAsync(universe.Id);
        Guid T(string key) => rows.NodeTypes.Single(t => t.Key == key).Id;
        return new Setup(universe.Id, universe.RootNodeId, T("event"), T("moment"), T("person"), T("doc"), T("scene"), rows.ReferenceTypes.Single(t => t.Key == "mentions").Id);
    }

    [Fact]
    public async Task A_node_changes_type_and_keeps_its_ID_place_and_text()
    {
        var s = await CreateAsync();
        var node = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        node = await H.Nodes.EditAsync(node.RevisionId, new NodeEdit("Siege", "Of the old city", node.Tag));

        var changed = await H.Nodes.ChangeTypeAsync(node.RevisionId, s.Moment);

        Assert.Equal(node.NodeId, changed.NodeId);
        Assert.Equal(s.Moment, changed.NodeTypeId);
        Assert.Equal(("Siege", "Of the old city", s.Root), (changed.Name, changed.Description, changed.ParentNodeId));
        Assert.NotEqual(node.RevisionId, changed.RevisionId);
        var live = (await H.Snapshots.GetUniverseNodesAsync(s.Universe, at: null)).Single(n => n.NodeId == node.NodeId);
        Assert.Equal(s.Moment, live.NodeTypeId);
    }

    [Fact]
    public async Task A_stale_revision_is_a_conflict()
    {
        var s = await CreateAsync();
        var node = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        await H.Nodes.ChangeTypeAsync(node.RevisionId, s.Moment);

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Nodes.ChangeTypeAsync(node.RevisionId, s.Event));
    }

    [Fact]
    public async Task The_new_type_must_be_allowed_under_the_parent_and_not_archived()
    {
        var s = await CreateAsync();
        var scene = await H.Nodes.CreateAsync((await H.Nodes.CreateAsync(s.Root, s.Event, "Siege")).NodeId, s.Scene, "Breach");

        // An Event may hold Scenes but not Persons.
        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.ChangeTypeAsync(scene.RevisionId, s.Person));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.ChangeTypeAsync(scene.RevisionId, scene.NodeTypeId));
    }

    [Fact]
    public async Task A_node_can_not_change_to_a_type_that_cannot_hold_its_children()
    {
        var s = await CreateAsync();
        var siege = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        await H.Nodes.CreateAsync(siege.NodeId, s.Scene, "Breach");

        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.ChangeTypeAsync(siege.RevisionId, s.Moment));
    }

    [Fact]
    public async Task A_node_can_not_change_between_a_type_with_a_document_and_one_without()
    {
        var s = await CreateAsync();
        var doc = await H.Nodes.CreateAsync(s.Root, s.Doc, "Notes");

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.ChangeTypeAsync(doc.RevisionId, s.Event));
    }

    [Fact]
    public async Task A_node_can_not_change_type_while_a_link_would_no_longer_be_allowed()
    {
        var s = await CreateAsync();
        var siege = await H.Nodes.CreateAsync(s.Root, s.Event, "Siege");
        var kaladin = await H.Nodes.CreateAsync(s.Root, s.Person, "Kaladin");
        var link = await H.References.AddAsync(siege.NodeId, kaladin.NodeId, s.Mentions);

        var failure = await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.ChangeTypeAsync(siege.RevisionId, s.Moment));
        Assert.Contains("mentions", failure.Message, StringComparison.Ordinal);

        await H.References.RemoveAsync(link.Id);
        var changed = await H.Nodes.ChangeTypeAsync(siege.RevisionId, s.Moment);
        Assert.Equal(s.Moment, changed.NodeTypeId);
    }

    [Fact]
    public async Task The_universe_itself_has_no_type_to_change()
    {
        var s = await CreateAsync();
        var root = (await H.Snapshots.GetUniverseNodesAsync(s.Universe, at: null)).Single(n => n.NodeId == s.Root);

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.ChangeTypeAsync(root.RevisionId, s.Event));
    }
}
