using System.Text.Json;
using ReunionLiterary.Core.Structures;
using Codes = ReunionLiterary.Core.Structures.StructureValidator.Codes;

namespace ReunionLiterary.Core.Tests.Structures;

public class BuiltInTemplateTests
{
    [Fact]
    public void All_built_ins_load_and_are_valid_without_warnings()
    {
        Assert.Equal([BuiltInTemplates.TrwEdit3ClassicKey, BuiltInTemplates.BlankKey, BuiltInTemplates.HistoryKey], BuiltInTemplates.All.Select(t => t.Key));
        foreach (var template in BuiltInTemplates.All)
        {
            var result = template.Structure.Validate();
            Assert.True(result.Issues.Count == 0, $"{template.Key}: {string.Join("; ", result.Issues.Select(i => i.Message))}");
            Assert.False(string.IsNullOrWhiteSpace(template.Name));
            Assert.False(string.IsNullOrWhiteSpace(template.Description));
        }
    }

    [Fact]
    public void Built_in_ids_are_fixed_and_distinct()
    {
        Assert.Equal(BuiltInTemplates.TrwEdit3ClassicId, BuiltInTemplates.TrwEdit3Classic.Id);
        Assert.Equal(BuiltInTemplates.BlankId, BuiltInTemplates.Blank.Id);
        Assert.Equal(BuiltInTemplates.HistoryId, BuiltInTemplates.History.Id);
        Assert.Equal(3, BuiltInTemplates.All.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void Classic_matches_the_A9_tables()
    {
        var s = BuiltInTemplates.TrwEdit3Classic.Structure;

        Assert.Equal(["textLibrary", "referenceTopics", "scratchpad"], s.Views.OrderBy(v => v.SortOrder).Select(v => v.Key));
        Assert.Equal([ViewKind.Tree, ViewKind.TabbedLists, ViewKind.List], s.Views.OrderBy(v => v.SortOrder).Select(v => v.Kind));
        Assert.Equal("appearsIn", s.Views.Single(v => v.Key == "referenceTopics").FilterReferenceTypeKey);

        Assert.Equal(14, s.NodeTypes.Count);
        Assert.All(s.NodeTypes, t => Assert.Equal(t.Key, t.SystemKey));
        Assert.Equal(["planningDocument", "storyText", "universe"], s.NodeTypes.Where(t => t.IsSystem).Select(t => t.Key).Order());
        Assert.Equal(["planningDocument", "storyText"], s.NodeTypes.Where(t => t.HasDocument).Select(t => t.Key).Order());

        // TRWEdit3's tab order: People, Places, Items, Events, Factions, Concepts.
        Assert.Equal(["People", "Places", "Items", "Events", "Factions", "Concepts"],
            s.NodeTypes.Where(t => t.ViewKey == "referenceTopics").OrderBy(t => t.SortOrder).Select(t => t.PluralName));
        Assert.Equal("New Topic", s.NodeTypes.Single(t => t.Key == "topic").DefaultNewName);

        var manuscript = s.NodeTypes.Where(t => t.ManuscriptRole != ManuscriptRole.None).ToDictionary(t => t.Key, t => t.ManuscriptRole);
        Assert.Equal(new Dictionary<string, ManuscriptRole>
        {
            ["book"] = ManuscriptRole.Manuscript,
            ["chapter"] = ManuscriptRole.Chapter,
            ["scene"] = ManuscriptRole.Section,
            ["storyText"] = ManuscriptRole.Text,
        }, manuscript);

        var storyText = s.ChildRules.Single(r => r.ChildKey == "storyText");
        Assert.Equal(("scene", 1, 1, true, ChildDisplay.EditButton), (storyText.ParentKey, storyText.Min, storyText.Max, storyText.AutoCreate, storyText.ChildDisplay));

        // Every type except the root and the two document types can hold planning documents.
        Assert.Equal(11, s.ChildRules.Count(r => r.ChildKey == "planningDocument" && r.ChildDisplay == ChildDisplay.DocumentsPanel));
        Assert.DoesNotContain(s.ChildRules, r => r.ParentKey == "topic" && r.ChildKey == "topic");
        Assert.All(s.ChildRules, r => Assert.Equal(ChildOrdering.Manual, r.Ordering));

        Assert.Equal(["appearsIn", "crossReference"], s.ReferenceTypes.Select(r => r.Key).Order());
        Assert.Equal(6, s.ReferenceRules.Count(r => r.ReferenceTypeKey == "appearsIn" && r.TargetTypeKey == "book"));

        Assert.Equal(["#FFFFFF", "#FF0000", "#FF9900", "#FFFF00", "#00CC00", "#0000FF", "#9900FF", "#FF00FF", "#777777", "#000000"], s.TagPalette);
        Assert.Equal("350", s.Settings["WordsPerPage"]);
        Assert.Equal("357", s.Settings["WordsPerMinute"]);
        Assert.Equal("100000", s.Settings["TypicalBookLength"]);
        Assert.Equal("english", s.Settings["SearchLanguage"]);
        Assert.Equal("false", s.Settings["IsProtected"]);
        Assert.Equal("", s.Settings["ManuscriptAuthorName"]);
    }

    [Fact]
    public void Blank_has_only_the_root_and_planning_documents()
    {
        var s = BuiltInTemplates.Blank.Structure;
        Assert.Equal(["planningDocument", "universe"], s.NodeTypes.Select(t => t.Key).Order());
        Assert.Equal("main", Assert.Single(s.Views).Key);
        Assert.Equal(ChildDisplay.DocumentsPanel, Assert.Single(s.ChildRules).ChildDisplay);
        Assert.Equal("crossReference", Assert.Single(s.ReferenceTypes).Key);
        Assert.Equal(BuiltInTemplates.TrwEdit3Classic.Structure.TagPalette, s.TagPalette);
    }
}

public class StructureJsonTests
{
    [Fact]
    public void Round_trips_without_changes()
    {
        var original = BuiltInTemplates.TrwEdit3Classic.Structure;
        var json = StructureJson.Serialize(original);
        var copy = StructureJson.Deserialize(json);
        Assert.Equal(json, StructureJson.Serialize(copy));
    }

    [Fact]
    public void Uses_camel_case_names_and_enum_strings()
    {
        var json = StructureJson.Serialize(BuiltInTemplates.TrwEdit3Classic.Structure);
        Assert.Contains("\"childRules\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\": \"tabbedLists\"", json, StringComparison.Ordinal);
        Assert.Contains("\"childDisplay\": \"editButton\"", json, StringComparison.Ordinal);
        Assert.Contains("\"shape\": \"circle\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("null", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "views": [], "unknownThing": 1 }""")]                                       // unknown member
    [InlineData("""{ "views": [ { "key": "v", "name": "V", "kind": 0 } ] }""")]                   // enum as number
    [InlineData("""{ "views": [ { "name": "V" } ] }""")]                                           // missing required key
    [InlineData("""{ "nodeTypes": [ { "key": "t", "name": "T", "pluralName": "Ts", "defaultTag": { "shape": "circle", "fill": 12, "stroke": 0, "background": 0 } } ] }""")]
    public void Rejects_malformed_definitions(string json) =>
        Assert.ThrowsAny<Exception>(() => StructureJson.Deserialize(json));
}

public class StructureValidatorTests
{
    // A small valid structure to break one rule at a time.
    private static UniverseStructure Valid() => new()
    {
        Views = [new() { Key = "main", Name = "Main", Kind = ViewKind.Tree }],
        NodeTypes =
        [
            new() { Key = "universe", SystemKey = "universe", IsSystem = true, Name = "Universe", PluralName = "Universes" },
            new() { Key = "folder", Name = "Folder", PluralName = "Folders", DefaultNewName = "New Folder", ViewKey = "main" },
            new() { Key = "note", Name = "Note", PluralName = "Notes", DefaultNewName = "New Note", HasDocument = true },
        ],
        ChildRules =
        [
            new() { ParentKey = "universe", ChildKey = "folder" },
            new() { ParentKey = "folder", ChildKey = "note" },
        ],
        ReferenceTypes = [new() { Key = "link", Name = "Link", ForwardLabel = "links to", ReverseLabel = "linked from" }],
        TagPalette = BuiltInTemplates.Blank.Structure.TagPalette,
    };

    private static void AssertError(UniverseStructure s, string code)
    {
        var result = s.Validate();
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, i => i.Code == code);
    }

    [Fact]
    public void The_test_structure_is_valid() => Assert.Empty(Valid().Validate().Issues);

    [Fact]
    public void Rule1_needs_exactly_one_root()
    {
        var s = Valid();
        AssertError(s with { NodeTypes = s.NodeTypes.Where(t => t.Key != "universe").ToList() }, Codes.RootCount);
        AssertError(s with { NodeTypes = [.. s.NodeTypes, s.NodeTypes[0] with { Key = "universe2" }] }, Codes.RootCount);
    }

    [Fact]
    public void Rule1_root_has_no_view_and_is_never_a_child()
    {
        var s = Valid();
        AssertError(s with { NodeTypes = [s.NodeTypes[0] with { ViewKey = "main" }, .. s.NodeTypes.Skip(1)] }, Codes.RootHasView);
        AssertError(s with { ChildRules = [.. s.ChildRules, new() { ParentKey = "folder", ChildKey = "universe" }] }, Codes.RootIsChild);
    }

    [Fact]
    public void Rule2_keys_are_unique_and_resolve()
    {
        var s = Valid();
        AssertError(s with { Views = [.. s.Views, s.Views[0]] }, Codes.DuplicateKey);
        AssertError(s with { NodeTypes = [.. s.NodeTypes, s.NodeTypes[2]] }, Codes.DuplicateKey);
        AssertError(s with { ChildRules = [.. s.ChildRules, new() { ParentKey = "folder", ChildKey = "missing" }] }, Codes.UnknownKey);
        AssertError(s with { NodeTypes = [.. s.NodeTypes.Take(1), s.NodeTypes[1] with { ViewKey = "nowhere" }, s.NodeTypes[2]] }, Codes.UnknownKey);
        AssertError(s with { ReferenceRules = [new() { ReferenceTypeKey = "link", SourceTypeKey = "ghost" }] }, Codes.UnknownKey);
        AssertError(s with { ReferenceRules = [new() { ReferenceTypeKey = "nope" }] }, Codes.UnknownKey);
        AssertError(s with { ChildRules = [.. s.ChildRules, s.ChildRules[1]] }, Codes.DuplicateRule);
    }

    [Fact]
    public void Rule3_every_type_is_reachable()
    {
        var s = Valid();
        AssertError(s with { ChildRules = s.ChildRules.Take(1).ToList() }, Codes.Unreachable);
    }

    [Fact]
    public void Types_with_a_view_must_be_allowed_under_the_root()
    {
        var s = Valid();
        AssertError(s with { ChildRules = s.ChildRules.Skip(1).ToList() }, Codes.TopLevelNotUnderRoot);
    }

    [Fact]
    public void Rule4_min_max_and_edit_button()
    {
        var s = Valid();
        AssertError(s with { ChildRules = [s.ChildRules[0], s.ChildRules[1] with { Min = 3, Max = 2 }] }, Codes.MinMax);
        AssertError(s with { ChildRules = [s.ChildRules[0], s.ChildRules[1] with { Min = -1 }] }, Codes.MinMax);
        AssertError(s with { ChildRules = [s.ChildRules[0], s.ChildRules[1] with { ChildDisplay = ChildDisplay.EditButton }] }, Codes.EditButtonRule);

        var noDocument = s with { NodeTypes = [.. s.NodeTypes.Take(2), s.NodeTypes[2] with { HasDocument = false }] };
        AssertError(noDocument with { ChildRules = [s.ChildRules[0], s.ChildRules[1] with { ChildDisplay = ChildDisplay.EditButton, Max = 1 }] }, Codes.EditButtonRule);
    }

    [Fact]
    public void Rule5_auto_create_cycles_are_rejected()
    {
        var s = Valid();
        var loop = s with
        {
            ChildRules =
            [
                s.ChildRules[0],
                s.ChildRules[1] with { Min = 1, AutoCreate = true },
                new() { ParentKey = "note", ChildKey = "folder", Min = 1, AutoCreate = true },
            ],
        };
        AssertError(loop, Codes.AutoCreateCycle);

        // The same loop is fine when nothing is created automatically, or nothing is required.
        Assert.True((loop with { ChildRules = [loop.ChildRules[0], loop.ChildRules[1], loop.ChildRules[2] with { AutoCreate = false }] }).Validate().IsValid);
        Assert.True((loop with { ChildRules = [loop.ChildRules[0], loop.ChildRules[1], loop.ChildRules[2] with { Min = 0 }] }).Validate().IsValid);

        var self = s with { ChildRules = [.. s.ChildRules, new() { ParentKey = "note", ChildKey = "note", Min = 1, AutoCreate = true }] };
        AssertError(self, Codes.AutoCreateCycle);
    }

    [Fact]
    public void Rule6_nested_rules_outside_tree_views_are_warnings()
    {
        var s = Valid() with { Views = [new() { Key = "main", Name = "Main", Kind = ViewKind.List }] };
        var result = s.Validate();
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, i => i.Code == Codes.NestedWithoutTree);
    }

    [Fact]
    public void Rule7_view_filters_must_name_a_reference_type()
    {
        var s = Valid();
        Assert.True((s with { Views = [s.Views[0] with { FilterReferenceTypeKey = "link" }] }).Validate().IsValid);
        AssertError(s with { Views = [s.Views[0] with { FilterReferenceTypeKey = "nope" }] }, Codes.UnknownKey);
    }

    [Fact]
    public void Colors_palette_text_and_version_are_checked()
    {
        var s = Valid();
        AssertError(s with { NodeTypes = [.. s.NodeTypes.Take(2), s.NodeTypes[2] with { ColorHex = "red" }] }, Codes.BadColor);
        AssertError(s with { TagPalette = ["#FFFFFF"] }, Codes.Palette);
        AssertError(s with { TagPalette = [.. s.TagPalette.Take(9), "#FF000000"] }, Codes.BadColor);
        AssertError(s with { NodeTypes = [.. s.NodeTypes.Take(2), s.NodeTypes[2] with { DefaultNewName = " " }] }, Codes.MissingText);
        AssertError(s with { DefinitionVersion = 99 }, Codes.Version);
    }

    [Theory]
    [InlineData("WordsPerPage", "abc")]
    [InlineData("WordsPerPage", "0")]
    [InlineData("WordsPerMinute", "-5")]
    [InlineData("TypicalBookLength", "1,000")]
    [InlineData("IsProtected", "True")]
    [InlineData("SearchLanguage", "klingon")]
    public void Setting_defaults_must_have_their_type_A9(string key, string value)
    {
        var s = Valid();
        var settings = new Dictionary<string, string>(s.Settings, StringComparer.Ordinal) { [key] = value };

        AssertError(s with { Settings = settings }, Codes.BadSetting);
    }

    [Fact]
    public void Unknown_settings_and_free_text_settings_are_not_checked_A9()
    {
        Assert.True(UniverseSettingKeys.TryValidate("Custom", "anything", out _));
        Assert.True(UniverseSettingKeys.TryValidate(UniverseSettingKeys.ManuscriptAuthorName, "", out _));
        Assert.True(UniverseSettingKeys.TryValidate(UniverseSettingKeys.WordsPerPage, "350", out _));
    }
}
