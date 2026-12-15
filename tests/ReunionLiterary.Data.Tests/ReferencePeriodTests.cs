using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Reference types that read the same from both ends (stored once, lower node ID first) and ones that last for a period
/// (optional start and end dates, repeats allowed): the "directional" and "timed" settings.
/// </summary>
public abstract class ReferencePeriodTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ReferencePeriodTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ReferencePeriodTests(server);

    protected override bool UserIsServerAdmin => true;

    private sealed record Family(UniverseSummary Universe, UniverseStructure Structure, int Version, Guid PersonType, Guid NoteType, Dictionary<string, Guid> Refs);

    /// <summary>
    /// A Blank universe with Person and Note types under the root and four reference types: <c>spouse</c> (both ways, timed,
    /// person–person), <c>friend</c> (both ways, always), <c>childOf</c> (one way, always) and <c>worksWith</c> (both ways, person–note).
    /// </summary>
    private async Task<Family> CreateAsync()
    {
        var universe = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Family");
        var state = await H.Structures.GetAsync(universe.Id);
        NodeTypeDefinition Type(string key, string name) => new() { Key = key, Name = name, PluralName = name + "s", DefaultNewName = "New " + name, ViewKey = "main", SortOrder = 5, ColorHex = "#112233" };
        ReferenceTypeDefinition Ref(string key, bool directional, bool timed, string reverse) =>
            new() { Key = key, Name = key, ForwardLabel = key, ReverseLabel = directional ? reverse : key, IsDirectional = directional, IsTimed = timed };
        var structure = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes, Type("person", "Person"), Type("note", "Note")],
            ChildRules =
            [
                .. state.Structure.ChildRules,
                new ChildRuleDefinition { ParentKey = "universe", ChildKey = "person", ChildDisplay = ChildDisplay.Nested },
                new ChildRuleDefinition { ParentKey = "universe", ChildKey = "note", ChildDisplay = ChildDisplay.Nested },
            ],
            ReferenceTypes =
            [
                .. state.Structure.ReferenceTypes,
                Ref("spouse", directional: false, timed: true, ""),
                Ref("friend", directional: false, timed: false, ""),
                Ref("childOf", directional: true, timed: false, "parentOf"),
                Ref("worksWith", directional: false, timed: false, ""),
            ],
            ReferenceRules =
            [
                .. state.Structure.ReferenceRules,
                new ReferenceRuleDefinition { ReferenceTypeKey = "spouse", SourceTypeKey = "person", TargetTypeKey = "person" },
                new ReferenceRuleDefinition { ReferenceTypeKey = "friend", SourceTypeKey = "person", TargetTypeKey = "person" },
                new ReferenceRuleDefinition { ReferenceTypeKey = "childOf", SourceTypeKey = "person", TargetTypeKey = "person" },
                new ReferenceRuleDefinition { ReferenceTypeKey = "worksWith", SourceTypeKey = "person", TargetTypeKey = "note" },
            ],
        };
        var (version, _) = await H.Structures.ApplyAsync(universe.Id, structure, state.Version);
        var rows = await H.Universes.GetStructureRowsAsync(universe.Id);
        return new Family(
            universe, structure, version,
            rows.NodeTypes.Single(t => t.Key == "person").Id, rows.NodeTypes.Single(t => t.Key == "note").Id,
            rows.ReferenceTypes.ToDictionary(t => t.Key, t => t.Id));
    }

    private async Task<NodeSnapshot> PersonAsync(Family f, string name) => await H.Nodes.CreateAsync(f.Universe.RootNodeId, f.PersonType, name);

    [Fact]
    public async Task A_two_way_link_is_stored_once_with_the_lower_ID_first_whichever_way_it_was_added_R05()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");
        var (low, high) = a.NodeId.CompareTo(b.NodeId) < 0 ? (a, b) : (b, a);

        var link = await H.References.AddAsync(high.NodeId, low.NodeId, f.Refs["friend"]);

        Assert.Equal(low.NodeId, link.SourceNodeId);
        Assert.Equal(high.NodeId, link.TargetNodeId);
        Assert.Single(await H.References.GetOutgoingAsync(low.NodeId));
        Assert.Single(await H.References.GetIncomingAsync(high.NodeId));
        await AssertFailsAsync(DataErrorCode.DuplicateReference, () => H.References.AddAsync(low.NodeId, high.NodeId, f.Refs["friend"]));
        await AssertFailsAsync(DataErrorCode.DuplicateReference, () => H.References.AddAsync(high.NodeId, low.NodeId, f.Refs["friend"]));
    }

    [Fact]
    public async Task A_one_way_link_keeps_its_direction_and_both_directions_can_exist()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");

        var link = await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["childOf"]);
        await H.References.AddAsync(b.NodeId, a.NodeId, f.Refs["childOf"]);

        Assert.Equal(a.NodeId, link.SourceNodeId);
        Assert.Equal(2, (await H.References.GetOutgoingAsync(a.NodeId)).Count + (await H.References.GetOutgoingAsync(b.NodeId)).Count);
    }

    [Fact]
    public async Task A_node_cannot_be_linked_to_itself()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");

        await AssertFailsAsync(DataErrorCode.ReferenceNotAllowed, () => H.References.AddAsync(a.NodeId, a.NodeId, f.Refs["friend"]));
    }

    [Fact]
    public async Task The_rules_of_a_two_way_type_match_either_way_round_but_a_one_way_type_stays_strict()
    {
        var f = await CreateAsync();
        var person = await PersonAsync(f, "Ann");
        var note = await H.Nodes.CreateAsync(f.Universe.RootNodeId, f.NoteType, "Letter");

        await H.References.AddAsync(note.NodeId, person.NodeId, f.Refs["worksWith"]);

        var other = await PersonAsync(f, "Bob");
        await AssertFailsAsync(DataErrorCode.ReferenceNotAllowed, () => H.References.AddAsync(other.NodeId, note.NodeId, f.Refs["childOf"]));
    }

    [Fact]
    public async Task A_timed_link_keeps_its_dates_and_checks_them()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");

        var link = await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["spouse"], "1955-06", "1980");

        Assert.Equal(("1955-06", "1980"), (link.Start, link.End));
        var read = Assert.Single(await H.References.GetOutgoingAsync(link.SourceNodeId));
        Assert.Equal(("1955-06", "1980"), (read.Start, read.End));

        var c = await PersonAsync(f, "Cat");
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.References.AddAsync(a.NodeId, c.NodeId, f.Refs["spouse"], "June 1955"));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.References.AddAsync(a.NodeId, c.NodeId, f.Refs["spouse"], "1955-02-30"));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.References.AddAsync(a.NodeId, c.NodeId, f.Refs["spouse"], "1990", "1985"));
        await H.References.AddAsync(a.NodeId, c.NodeId, f.Refs["spouse"], "1955-06", "1955");
    }

    [Fact]
    public async Task A_link_that_is_always_true_takes_no_dates()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["childOf"], "1955"));
        var link = await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["childOf"], "", null);
        Assert.Equal(("", ""), (link.Start, link.End));
    }

    [Fact]
    public async Task A_timed_pair_can_be_linked_again_for_another_period_but_not_for_the_same_start()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");
        await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["spouse"], "1955", "1970");

        await H.References.AddAsync(b.NodeId, a.NodeId, f.Refs["spouse"], "1990");

        Assert.Equal(2, (await H.References.GetOfTypeAsync(f.Universe.Id, f.Refs["spouse"])).Count);
        await AssertFailsAsync(DataErrorCode.DuplicateReference, () => H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["spouse"], "1990", "2000"));
    }

    [Fact]
    public async Task Changing_the_dates_closes_the_old_row_and_writes_a_new_one_so_history_shows_both()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");
        var original = await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["spouse"], "1955");
        var before = H.Tick();
        H.Tick();

        var changed = await H.References.UpdatePeriodAsync(original.Id, "1955", "1980");

        Assert.NotEqual(original.Id, changed.Id);
        Assert.Equal(("1955", "1980"), (changed.Start, changed.End));
        var now = Assert.Single(await H.References.GetOfTypeAsync(f.Universe.Id, f.Refs["spouse"]));
        Assert.Equal(changed.Id, now.Id);
        var then = Assert.Single(await H.References.GetOfTypeAsync(f.Universe.Id, f.Refs["spouse"], before));
        Assert.Equal(("1955", ""), (then.Start, then.End));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.References.UpdatePeriodAsync(changed.Id, "1990", "1980"));
    }

    [Fact]
    public async Task Changing_the_dates_of_a_link_that_is_always_true_is_refused()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");
        var link = await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["childOf"]);

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.References.UpdatePeriodAsync(link.Id, "1955", null));
    }

    [Fact]
    public async Task A_type_cannot_change_direction_once_links_exist_and_cannot_lose_its_periods_while_linked()
    {
        var f = await CreateAsync();
        var a = await PersonAsync(f, "Ann");
        var b = await PersonAsync(f, "Bob");
        await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["spouse"], "1955");
        await H.References.AddAsync(a.NodeId, b.NodeId, f.Refs["childOf"]);

        ReferenceTypeDefinition Change(string key, Func<ReferenceTypeDefinition, ReferenceTypeDefinition> edit) => edit(f.Structure.ReferenceTypes.Single(t => t.Key == key));
        async Task ApplyAsync(string key, Func<ReferenceTypeDefinition, ReferenceTypeDefinition> edit)
        {
            var state = await H.Structures.GetAsync(f.Universe.Id);
            var edited = state.Structure with { ReferenceTypes = [.. state.Structure.ReferenceTypes.Select(t => t.Key == key ? edit(t) : t)] };
            await H.Structures.ApplyAsync(f.Universe.Id, edited, state.Version);
        }

        await AssertFailsAsync(DataErrorCode.InvalidStructure, () => ApplyAsync("childOf", t => t with { IsDirectional = false, ReverseLabel = t.ForwardLabel }));
        await AssertFailsAsync(DataErrorCode.InvalidStructure, () => ApplyAsync("spouse", t => t with { IsTimed = false }));

        // Starting to track periods on a type that has links is fine: the existing links just have no dates.
        await ApplyAsync("childOf", t => t with { IsTimed = true });
        Assert.NotNull(Change("childOf", t => t));
        var link = Assert.Single(await H.References.GetOfTypeAsync(f.Universe.Id, f.Refs["childOf"]));
        Assert.Equal(("", ""), (link.Start, link.End));
    }

    [Fact]
    public void A_structure_whose_two_way_type_has_different_labels_is_invalid()
    {
        var structure = BuiltInTemplates.Blank.Structure with
        {
            ReferenceTypes = [.. BuiltInTemplates.Blank.Structure.ReferenceTypes, new ReferenceTypeDefinition { Key = "x", Name = "X", ForwardLabel = "a", ReverseLabel = "b", IsDirectional = false }],
        };

        Assert.Contains(StructureValidator.Validate(structure).Issues, i => i.Code == StructureValidator.Codes.LabelsDiffer);
    }
}
