using ReunionLiterary.Core.Structures;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>The editing rules of the structure editor (F-110.3, F-111, A.12), which live in <see cref="StructureDraft"/>, not in the component.</summary>
public sealed class StructureDraftTests
{
    private static StructureDraft Blank() => StructureDraft.From(BuiltInTemplates.Blank.Structure);

    [Fact]
    public void An_untouched_draft_gives_back_the_structure_it_was_made_from_A12()
    {
        foreach (var template in BuiltInTemplates.All)
        {
            var written = StructureDraft.From(template.Structure).ToStructure();

            // The lists come back in sort order rather than file order; everything in them, sort numbers included, is unchanged.
            Assert.Equal(Normalize(template.Structure), Normalize(written));
        }
    }

    private static string Normalize(UniverseStructure s) => StructureJson.Serialize(s with
    {
        Views = [.. s.Views.OrderBy(v => v.Key, StringComparer.Ordinal)],
        NodeTypes = [.. s.NodeTypes.OrderBy(t => t.Key, StringComparer.Ordinal)],
    });

    [Theory]
    [InlineData("Family Line", "familyLine")]
    [InlineData("Person", "person")]
    [InlineData("  spouse of  ", "spouseOf")]
    [InlineData("1950s", "n1950s")]
    [InlineData("???", "item")]
    public void A_key_is_made_from_the_name(string name, string key) =>
        Assert.Equal(key, StructureDraft.MakeKey(name, []));

    [Fact]
    public void A_key_that_is_taken_gets_a_number()
    {
        Assert.Equal("person3", StructureDraft.MakeKey("Person", ["person", "person2"]));
    }

    [Theory]
    [InlineData("Person", "Persons")]
    [InlineData("Family", "Families")]
    [InlineData("Event", "Events")]
    [InlineData("Branch", "Branches")]
    [InlineData("Day", "Days")]
    public void A_plural_is_suggested(string name, string plural) => Assert.Equal(plural, StructureDraft.Plural(name));

    [Fact]
    public void Renaming_a_type_does_not_change_its_key_so_rules_keep_pointing_at_it()
    {
        var draft = Blank();
        var note = draft.AddType("Note");
        draft.AddChildRule(draft.Root.Key, note.Key);

        note.Name = "Memo";

        Assert.Equal("note", note.Key);
        Assert.Contains(draft.ChildRules, r => r.ChildKey == "note");
        Assert.True(draft.Validate().IsValid);
    }

    [Fact]
    public void A_type_given_a_view_gets_the_rule_under_the_root_that_the_view_needs_A12()
    {
        var draft = Blank();
        var type = draft.AddType("Place");

        Assert.False(draft.Validate().IsValid); // no view and no rule: unreachable

        draft.SetView(type, "main");

        Assert.Contains(draft.ChildRules, r => r.ParentKey == draft.Root.Key && r.ChildKey == type.Key);
        Assert.True(draft.Validate().IsValid);
    }

    [Fact]
    public void Taking_a_type_out_of_its_view_removes_the_root_rule_that_placed_it_there_but_not_a_documents_rule()
    {
        var draft = Blank();
        var place = draft.AddType("Place", "main");
        Assert.Contains(draft.ChildRules, r => r.ParentKey == draft.Root.Key && r.ChildKey == place.Key);

        draft.SetView(place, null);

        Assert.DoesNotContain(draft.ChildRules, r => r.ParentKey == draft.Root.Key && r.ChildKey == place.Key);

        // Planning documents are under the root as a documents-panel child with no view: that rule stays.
        draft.SetView(draft.Type("planningDocument")!, "main");
        draft.SetView(draft.Type("planningDocument")!, null);
        Assert.Contains(draft.ChildRules, r => r.ParentKey == draft.Root.Key && r.ChildKey == "planningDocument" && r.ChildDisplay == ChildDisplay.DocumentsPanel);
    }

    [Fact]
    public void Removing_a_type_removes_its_rules_and_reference_rules()
    {
        var draft = Blank();
        var person = draft.AddType("Person", "main");
        draft.AddChildRule(person.Key, "planningDocument", ChildDisplay.DocumentsPanel);
        var spouse = draft.AddReferenceType("Spouse", "married to", "married to");
        draft.AddReferenceRule(spouse.Key, person.Key, person.Key);

        Assert.True(draft.RemoveType(person));

        Assert.DoesNotContain(draft.ChildRules, r => r.ParentKey == person.Key || r.ChildKey == person.Key);
        Assert.DoesNotContain(draft.ReferenceRules, r => r.SourceTypeKey == person.Key || r.TargetTypeKey == person.Key);
        Assert.True(draft.Validate().IsValid);
    }

    [Fact]
    public void System_types_cannot_be_removed_A12()
    {
        var draft = Blank();

        Assert.False(draft.RemoveType(draft.Root));
        Assert.False(draft.RemoveType(draft.Type("planningDocument")!));
        Assert.Equal(2, draft.Types.Count);
    }

    [Fact]
    public void Removing_a_view_leaves_its_types_flagged_as_unreachable_until_they_are_placed_A12()
    {
        var draft = Blank();
        var type = draft.AddType("Place", "main");

        draft.RemoveView(draft.Views[0]);

        Assert.Null(type.ViewKey);
        Assert.Contains(draft.Validate().Errors, e => e.Code == StructureValidator.Codes.Unreachable);
    }

    [Fact]
    public void Removing_a_reference_type_clears_a_view_filter_that_used_it()
    {
        var draft = Blank();
        draft.Views[0].FilterReferenceTypeKey = "crossReference";

        draft.RemoveReferenceType(draft.ReferenceType("crossReference")!);

        Assert.Null(draft.Views[0].FilterReferenceTypeKey);
        Assert.DoesNotContain(draft.ReferenceRules, r => r.ReferenceTypeKey == "crossReference");
        Assert.True(draft.Validate().IsValid);
    }

    [Fact]
    public void The_edit_button_means_exactly_one_document_child_A12_rule_4()
    {
        var draft = Blank();
        var person = draft.AddType("Person", "main");
        var bio = draft.AddType("Biography", hasDocument: true);
        var rule = draft.AddChildRule(person.Key, bio.Key, ChildDisplay.EditButton)!;

        Assert.Equal(1, rule.Max);
        Assert.True(draft.Validate().IsValid);

        StructureDraft.SetDisplay(rule, ChildDisplay.Nested);
        Assert.Null(rule.Max);

        rule.Max = 5;
        StructureDraft.SetDisplay(rule, ChildDisplay.EditButton);
        Assert.Equal(1, rule.Max);
    }

    [Fact]
    public void A_pair_gets_only_one_rule_and_the_root_is_never_a_child()
    {
        var draft = Blank();
        var type = draft.AddType("Note", "main");

        Assert.Null(draft.AddChildRule(draft.Root.Key, type.Key));
        Assert.Null(draft.AddChildRule(type.Key, draft.Root.Key));
    }

    [Fact]
    public void Moving_a_view_or_type_changes_its_order_and_nothing_else()
    {
        var draft = Blank();
        draft.AddView("Second");
        draft.AddView("Third");

        draft.MoveView(draft.Views[2], -1);
        draft.MoveView(draft.Views[0], -1); // already first: no change

        var views = draft.ToStructure().Views;
        Assert.Equal(["main", "third", "second"], views.Select(v => v.Key));
        Assert.Equal(views.OrderBy(v => v.SortOrder).Select(v => v.Key), views.Select(v => v.Key));
    }

    [Fact]
    public void Problems_are_reported_in_words_not_codes()
    {
        var draft = Blank();
        draft.TagPalette.RemoveAt(0);
        draft.AddType("Orphan");

        var issues = draft.Validate().Errors.ToList();

        Assert.Contains(issues, e => e.Code == StructureValidator.Codes.Palette);
        Assert.Contains(issues, e => e.Code == StructureValidator.Codes.Unreachable && e.Message.Contains("orphan", StringComparison.Ordinal));
    }

    [Fact]
    public void A_reference_type_that_reads_the_same_from_both_ends_has_one_label_and_one_rule_per_pair()
    {
        var draft = Blank();
        var person = draft.AddType("Person", "main");
        var friend = draft.AddReferenceType("Friend", "friend of", "friend of!");
        draft.AddReferenceRule(friend.Key, person.Key, person.Key);

        draft.SetDirectional(friend, false);
        StructureDraft.SetForwardLabel(friend, "friends with");

        Assert.Equal("friends with", friend.ReverseLabel);
        var definition = draft.ToStructure().ReferenceTypes.Single(r => r.Key == friend.Key);
        Assert.False(definition.IsDirectional);
        Assert.Equal("friends with", definition.ReverseLabel);
        Assert.True(draft.Validate().IsValid);
    }

    [Fact]
    public void A_two_way_type_refuses_the_mirror_of_a_rule_it_has_and_switching_to_two_way_drops_mirrored_rules()
    {
        var draft = Blank();
        var person = draft.AddType("Person", "main");
        var note = draft.AddType("Note", "main");
        var works = draft.AddReferenceType("Works with", "works with", "worked on by");
        draft.AddReferenceRule(works.Key, person.Key, note.Key);
        draft.AddReferenceRule(works.Key, note.Key, person.Key); // fine while it reads one way

        draft.SetDirectional(works, false);

        Assert.Single(draft.ReferenceRules, r => r.ReferenceTypeKey == works.Key);
        Assert.Null(draft.AddReferenceRule(works.Key, note.Key, person.Key));
        Assert.Null(draft.AddReferenceRule(works.Key, person.Key, note.Key));
    }

    [Fact]
    public void Reference_settings_survive_a_round_trip_and_new_types_default_to_one_way_and_always()
    {
        var draft = Blank();
        var plain = draft.AddReferenceType("Child of", "child of", "parent of");
        var marriage = draft.AddReferenceType("Spouse", "married to", "ignored", isDirectional: false, isTimed: true);

        Assert.True(plain.IsDirectional);
        Assert.False(plain.IsTimed);
        var again = StructureDraft.From(StructureJson.Deserialize(StructureJson.Serialize(draft.ToStructure()))).ToStructure();
        var spouse = again.ReferenceTypes.Single(r => r.Key == marriage.Key);
        Assert.False(spouse.IsDirectional);
        Assert.True(spouse.IsTimed);
        Assert.Equal("married to", spouse.ReverseLabel);
    }

    [Fact]
    public void A_template_written_before_these_settings_reads_as_one_way_and_always()
    {
        var json = StructureJson.Serialize(BuiltInTemplates.TrwEdit3Classic.Structure).Replace("\"isDirectional\":true,", "", StringComparison.Ordinal).Replace("\"isTimed\":false,", "", StringComparison.Ordinal);

        var structure = StructureJson.Deserialize(json);

        Assert.All(structure.ReferenceTypes, r => Assert.True(r.IsDirectional && !r.IsTimed));
    }
}
