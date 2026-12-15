using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>
/// The structure editor's purpose (F-110.3): building a structure nobody shipped. This one is a family history: a family tree of
/// people with documents, and a chronological timeline of events that involve them. It is built only through
/// <see cref="StructureDraft"/>, the way the editor builds it, then used for real.
/// </summary>
public sealed class FamilyTreeStructureTests : IAsyncLifetime
{
    private LocalApp _app = default!;

    public async ValueTask InitializeAsync() => _app = await LocalApp.CreateAsync();

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    /// <summary>The family structure, step by step, as it is made in the editor starting from the Blank template.</summary>
    internal static StructureDraft BuildFamilyStructure()
    {
        var draft = StructureDraft.From(BuiltInTemplates.Blank.Structure);

        // Views: the family tree and the timeline.
        var tree = draft.Views[0];
        tree.Name = "Family Tree";
        var timeline = draft.AddView("Family Timeline");

        // Types.
        var line = draft.AddType("Family Line", tree.Key);
        line.ColorHex = "#8B5A2B";
        var person = draft.AddType("Person");
        person.ColorHex = "#2E7D32";
        person.PluralName = "People";
        person.DefaultNewName = "New Person";
        var biography = draft.AddType("Biography", hasDocument: true);
        biography.DefaultNewName = "Biography";
        biography.PluralName = "Biographies";
        var period = draft.AddType("Period", timeline.Key);
        period.ColorHex = "#6A1B9A";
        var eventType = draft.AddType("Event", timeline.Key, hasDocument: true);
        eventType.ColorHex = "#C62828";

        // What goes where: lines hold people, people hold their children, a biography, and any documents; events sit in periods.
        draft.AddChildRule(line.Key, person.Key)!.CreateLabel = "Add the first person";
        draft.AddChildRule(person.Key, person.Key)!.CreateLabel = "Add a child";
        var bio = draft.AddChildRule(person.Key, biography.Key, ChildDisplay.EditButton)!;
        bio.Min = 1;
        bio.AutoCreate = true;
        draft.AddChildRule(person.Key, "planningDocument", ChildDisplay.DocumentsPanel);
        draft.AddChildRule(line.Key, "planningDocument", ChildDisplay.DocumentsPanel);
        draft.AddChildRule(period.Key, eventType.Key)!.Ordering = ChildOrdering.Alphabetical;
        draft.ChildRules.Single(r => r.ParentKey == draft.Root.Key && r.ChildKey == eventType.Key).Ordering = ChildOrdering.Alphabetical;
        draft.AddChildRule(period.Key, "planningDocument", ChildDisplay.DocumentsPanel);
        draft.AddChildRule(eventType.Key, "planningDocument", ChildDisplay.DocumentsPanel);

        // Links between nodes: an event involves people; people are married, or have a second parent.
        var involves = draft.AddReferenceType("Involves", "involves", "involved in");
        draft.AddReferenceRule(involves.Key, eventType.Key, person.Key);
        var spouse = draft.AddReferenceType("Spouse", "married to", "", isDirectional: false, isTimed: true);
        draft.AddReferenceRule(spouse.Key, person.Key, person.Key);
        var parent = draft.AddReferenceType("Other parent", "child of", "parent of");
        draft.AddReferenceRule(parent.Key, person.Key, person.Key);
        timeline.FilterReferenceTypeKey = involves.Key;

        return draft;
    }

    [Fact]
    public void The_family_structure_is_valid_and_has_no_warnings_A12()
    {
        var result = BuildFamilyStructure().Validate();

        Assert.True(result.IsValid, string.Join(" ", result.Errors.Select(e => e.Message)));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void The_family_structure_survives_being_written_and_read_again()
    {
        var structure = BuildFamilyStructure().ToStructure();

        var again = StructureDraft.From(StructureJson.Deserialize(StructureJson.Serialize(structure))).ToStructure();

        Assert.Equal(StructureJson.Serialize(structure), StructureJson.Serialize(again));
    }

    [Fact]
    public async Task A_family_history_can_be_documented_in_a_universe_made_from_it()
    {
        var templates = _app.Get<TemplateService>();
        var template = await templates.CreateAsync("Family history", "A family tree and a timeline", BuildFamilyStructure().ToStructure());
        var universe = await _app.Get<UniverseService>().CreateFromTemplateAsync(template.Id, "The Timmermans");
        var rows = await _app.Get<UniverseService>().GetStructureRowsAsync(universe.Id);
        var type = rows.NodeTypes.ToDictionary(t => t.Key, t => t.Id);
        var nodes = _app.Get<NodeService>();
        var references = _app.Get<ReferenceService>();

        // The family tree: a line, its first person, their child and grandchild, each with an automatic biography.
        var line = await nodes.CreateAsync(universe.RootNodeId, type["familyLine"], "Timmerman line");
        var grandpa = await nodes.CreateAsync(line.NodeId, type["person"], "Grandpa");
        var dad = await nodes.CreateAsync(grandpa.NodeId, type["person"], "Dad");
        var me = await nodes.CreateAsync(dad.NodeId, type["person"], "Me");
        var letter = await nodes.CreateAsync(grandpa.NodeId, type["planningDocument"], "Letter from the old country");
        var snapshots = _app.Get<SnapshotService>();
        foreach (var person in new[] { grandpa, dad, me })
        {
            Assert.Contains(await snapshots.GetChildrenAsync(person.NodeId), c => c.NodeTypeId == type["biography"]);
        }

        // The timeline: events in periods, which sort by name, so a year in the name keeps them in order.
        var period = await nodes.CreateAsync(universe.RootNodeId, type["period"], "1950s");
        var wedding = await nodes.CreateAsync(period.NodeId, type["event"], "1957 Wedding");
        await nodes.CreateAsync(period.NodeId, type["event"], "1952 Emigration");
        await nodes.CreateAsync(period.NodeId, type["event"], "1955 First house");
        var standalone = await nodes.CreateAsync(universe.RootNodeId, type["event"], "1999 Reunion");

        // Events are linked to the family members they involve; a couple is linked to each other.
        await references.AddAsync(wedding.NodeId, grandpa.NodeId, rows.ReferenceTypes.Single(r => r.Key == "involves").Id);
        await references.AddAsync(standalone.NodeId, me.NodeId, rows.ReferenceTypes.Single(r => r.Key == "involves").Id);
        await references.AddAsync(dad.NodeId, grandpa.NodeId, rows.ReferenceTypes.Single(r => r.Key == "otherParent").Id);
        var wife = await nodes.CreateAsync(line.NodeId, type["person"], "Grandma");
        var spouse = rows.ReferenceTypes.Single(r => r.Key == "spouse").Id;
        await references.AddAsync(wife.NodeId, grandpa.NodeId, spouse, "1957", "");

        var model = await _app.LoadAsync(universe.Id);
        Assert.Equal(["main", "familyTimeline"], model.Views.Select(v => v.Key));
        Assert.Equal(["Family Tree", "Family Timeline"], model.Views.Select(v => v.Name));
        Assert.Equal(["+ Family Line"], model.TopLevelChoices(model.View("main")!).Select(c => c.Label));
        Assert.Equal(["+ Period", "+ Event"], model.TopLevelChoices(model.View("familyTimeline")!).Select(c => c.Label));

        // A person offers "Add a child", and their biography opens from the Edit button, their letters from the documents panel.
        Assert.Equal(["Add a child"], model.ChildChoices(model.Node(grandpa.NodeId)!, ChildDisplay.Nested).Select(c => c.Label));
        Assert.Equal([dad.NodeId], model.ChildrenShown(model.Node(grandpa.NodeId)!, ChildDisplay.Nested).Select(n => n.NodeId));
        Assert.Single(model.ChildrenShown(model.Node(grandpa.NodeId)!, ChildDisplay.EditButton));
        Assert.Equal([letter.NodeId], model.ChildrenShown(model.Node(grandpa.NodeId)!, ChildDisplay.DocumentsPanel).Select(n => n.NodeId));

        // The timeline is chronological, within a period and at the top level.
        Assert.Equal(["1952 Emigration", "1955 First house", "1957 Wedding"],
            model.ChildrenShown(model.Node(period.NodeId)!, ChildDisplay.Nested).Select(n => n.Name));

        // Events can be filtered by family member, and an event offers the people it can involve.
        var timeline = model.View("familyTimeline")!;
        Assert.Equal([grandpa.NodeId, dad.NodeId, me.NodeId, wife.NodeId], model.FilterTargets(timeline).Select(n => n.NodeId));
        Assert.True(model.PassesFilter(timeline, model.Node(wedding.NodeId)!, new HashSet<Guid> { grandpa.NodeId }));
        Assert.False(model.PassesFilter(timeline, model.Node(standalone.NodeId)!, new HashSet<Guid> { grandpa.NodeId }));
        Assert.Contains(model.LinkKinds(model.Node(wedding.NodeId)!), k => k.ReferenceType.Key == "involves" && k.IsForward);

        // A marriage reads the same from both ends: one section on each spouse, and the link carries its dates.
        foreach (var spouseNode in new[] { grandpa, wife })
        {
            var kind = Assert.Single(model.LinkKinds(model.Node(spouseNode.NodeId)!), k => k.ReferenceType.Key == "spouse");
            Assert.Equal("Married to", kind.Label);
            Assert.Equal(["person"], kind.OtherTypes.Select(t => t.Key));
        }

        var marriage = Assert.Single(await references.GetOfTypeAsync(universe.Id, spouse));
        Assert.Equal("1957", marriage.Start);
        var spouseView = Assert.Single(rows.ReferenceTypes, r => r.Key == "spouse");
        Assert.False(spouseView.IsDirectional);
        Assert.True(spouseView.IsTimed);
    }
}
