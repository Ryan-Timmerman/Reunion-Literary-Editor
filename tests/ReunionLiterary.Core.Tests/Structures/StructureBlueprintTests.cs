using System.Text.Json;
using ReunionLiterary.Core.Structures;
using BlueprintCodes = ReunionLiterary.Core.Structures.StructureBlueprint.Codes;
using Codes = ReunionLiterary.Core.Structures.StructureValidator.Codes;

namespace ReunionLiterary.Core.Tests.Structures;

// The design format agents write (W-14.12).
public class StructureBlueprintTests
{
    private static StructureBlueprint Small() => new()
    {
        Name = "Harbor Street Mysteries",
        Views = [new() { Key = "books", Name = "Books", Kind = "tree" }],
        ItemTypes =
        [
            new() { Key = "case", Name = "Case", Plural = "Cases", View = "books", Dates = "period", Color = "#4477AA" },
            new() { Key = "text", Name = "Text", Plural = "Texts", HasDocument = true, ManuscriptRole = "text" },
        ],
        Contains = [new() { Parent = "case", Child = "text", Show = "editButton", CreateAutomatically = true }],
        LinkTypes = [new() { Key = "relatedTo", Name = "Related", Forward = "related to", Directional = false, Pairs = [new() { From = "case", To = "case" }] }],
    };

    private static string All(BlueprintBuildResult result) => string.Join("; ", result.Issues.Select(i => i.Message));

    // Everything a blueprint is meant to carry, in a form that doesn't depend on list order or sort numbers.
    private static List<string> Describe(UniverseStructure s)
    {
        var lines = new List<string>();
        lines.AddRange(s.Views.OrderBy(v => v.SortOrder).Select((v, i) => $"view {i} {v.Key} {v.Name} {v.Kind} {v.FilterReferenceTypeKey}"));
        lines.AddRange(s.NodeTypes.Select(t =>
            $"type {t.Key} {t.Name} {t.PluralName} {t.DefaultNewName} {t.HasDocument} {t.DateMode} {t.ViewKey} {t.ColorHex} {t.ManuscriptRole}"));
        // The order of the types within each view is the order of its tabs.
        lines.AddRange(s.Views.Select(v => $"order {v.Key}: " + string.Join(",", s.NodeTypes.Where(t => t.ViewKey == v.Key).OrderBy(t => t.SortOrder).Select(t => t.Key))));
        lines.AddRange(s.ChildRules.Select(r =>
            $"contains {r.ParentKey} {r.ChildKey} {r.Min} {r.Max} {r.AutoCreate} {r.Ordering} {r.ChildDisplay}"));
        lines.AddRange(s.ReferenceTypes.Select(r => $"link {r.Key} {r.Name} {r.ForwardLabel} {r.ReverseLabel} {r.IsDirectional} {r.IsTimed}"));
        lines.AddRange(s.ReferenceRules.Select(r => $"pair {r.ReferenceTypeKey} {r.SourceTypeKey} {r.TargetTypeKey}"));
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    [Theory]
    [InlineData(BuiltInTemplates.TrwEdit3ClassicKey)]
    [InlineData(BuiltInTemplates.BlankKey)]
    [InlineData(BuiltInTemplates.HistoryKey)]
    public void Built_in_templates_survive_the_blueprint_round_trip_W_14_12(string key)
    {
        var template = BuiltInTemplates.Get(key);

        // Through JSON, as an agent gets it and sends it back.
        var json = StructureJson.Serialize(StructureBlueprint.FromStructure(template.Structure, template.Name, template.Description));
        var result = StructureJson.DeserializeBlueprint(json).Build();

        Assert.True(result.IsValid, All(result));
        Assert.Empty(result.Issues);
        Assert.Equal(Describe(template.Structure), Describe(result.Structure!));
        var labels = (UniverseStructure s) => s.ChildRules.Where(r => r.CreateLabel is not null && r.ChildKey != "planningDocument")
            .Select(r => $"{r.ParentKey} {r.ChildKey} {r.CreateLabel}").Order(StringComparer.Ordinal);
        Assert.Equal(labels(template.Structure), labels(result.Structure!));
    }

    [Fact]
    public void Build_adds_the_parts_every_structure_has_W_14_12()
    {
        var result = Small().Build();

        Assert.True(result.IsValid, All(result));
        var s = result.Structure!;
        Assert.Equal(["universe", "planningDocument", "case", "text"], s.NodeTypes.OrderBy(t => t.SortOrder).Select(t => t.Key));
        Assert.Equal("New Case", s.NodeTypes.Single(t => t.Key == "case").DefaultNewName);
        Assert.Contains(s.ChildRules, r => r is { ParentKey: "universe", ChildKey: "case", ChildDisplay: ChildDisplay.Nested });
        Assert.Contains(s.ChildRules, r => r is { ParentKey: "universe", ChildKey: "planningDocument" });
        // Planning documents go on every type without a document of its own.
        Assert.Equal(["case", "universe"], s.ChildRules.Where(r => r.ChildKey == "planningDocument").Select(r => r.ParentKey).Order());
        var edit = s.ChildRules.Single(r => r.ChildKey == "text");
        Assert.Equal((1, 1, true), (edit.Min, edit.Max, edit.AutoCreate));
        Assert.Equal("related to", s.ReferenceTypes.Single(r => r.Key == "relatedTo").ReverseLabel);
        Assert.Equal(["planningDocument", "text"], s.ReferenceRules.Where(r => r.ReferenceTypeKey == "crossReference").Select(r => r.SourceTypeKey!).Order());
        Assert.Equal(BuiltInTemplates.Blank.Structure.TagPalette, s.TagPalette);
        Assert.Equal(BuiltInTemplates.Blank.Structure.Settings, s.Settings);
    }

    [Theory]
    [InlineData("Books")]
    [InlineData("1books")]
    [InlineData("my-books")]
    [InlineData("books\n")]
    [InlineData("a12345678901234567890123456789012345678901234567890")]
    public void Keys_must_match_the_pattern_W_14_12(string key)
    {
        var result = (Small() with { Views = [.. Small().Views!, new() { Key = key, Name = "Other" }] }).Build();

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, i => i.Code == BlueprintCodes.BadKey);
    }

    [Theory]
    [InlineData("universe")]
    [InlineData("planningDocument")]
    [InlineData("crossReference")]
    public void Reserved_keys_cannot_be_defined_W_14_12(string key)
    {
        var blueprint = Small();
        BlueprintBuildResult[] results =
        [
            (blueprint with { Views = [.. blueprint.Views!, new() { Key = key, Name = "X" }] }).Build(),
            (blueprint with { ItemTypes = [.. blueprint.ItemTypes!, new() { Key = key, Name = "X", Plural = "Xs" }] }).Build(),
            (blueprint with { LinkTypes = [new() { Key = key, Name = "X", Forward = "x", Reverse = "y" }] }).Build(),
        ];

        Assert.All(results, r => Assert.Contains(r.Errors, i => i.Code == BlueprintCodes.ReservedKey));
    }

    [Theory]
    [InlineData("case", "planningDocument")]
    [InlineData("planningDocument", "case")]
    [InlineData("case", "universe")]
    public void Contains_cannot_place_reserved_types_W_14_12(string parent, string child)
    {
        var result = (Small() with { Contains = [.. Small().Contains!, new() { Parent = parent, Child = child }] }).Build();

        Assert.Contains(result.Errors, i => i.Code == BlueprintCodes.ReservedKey);
    }

    [Fact]
    public void Contains_may_name_the_universe_as_parent_W_14_12()
    {
        var result = (Small() with { Contains = [.. Small().Contains!, new() { Parent = "universe", Child = "case", Order = "byDate" }] }).Build();

        Assert.True(result.IsValid, All(result));
        Assert.Equal(ChildOrdering.ByDate, result.Structure!.ChildRules.Single(r => r is { ParentKey: "universe", ChildKey: "case" }).Ordering);
    }

    [Fact]
    public void A_refused_pair_end_does_not_become_any_type_W_14_12()
    {
        var link = new LinkTypeBlueprint { Key = "x", Name = "X", Forward = "x", Reverse = "y", Pairs = [new() { From = "universe", To = "case" }] };
        var result = (Small() with { LinkTypes = [link] }).Build();

        var issue = Assert.Single(result.Issues);
        Assert.Equal(BlueprintCodes.ReservedKey, issue.Code);
    }

    [Fact]
    public void Every_count_limit_is_refused_W_14_12()
    {
        static List<T> Many<T>(int count, Func<int, T> make) => [.. Enumerable.Range(0, count).Select(make)];

        var result = new StructureBlueprint
        {
            Name = "Big",
            Views = Many<ViewBlueprint?>(StructureBlueprint.MaxViews + 1, i => new() { Key = $"v{i}", Name = "V" }),
            ItemTypes = Many<ItemTypeBlueprint?>(StructureBlueprint.MaxItemTypes + 1, i => new() { Key = $"t{i}", Name = "T", Plural = "Ts" }),
            Contains = Many<ContainmentBlueprint?>(StructureBlueprint.MaxContains + 1, _ => new() { Parent = "t0", Child = "t1" }),
            LinkTypes = Many<LinkTypeBlueprint?>(StructureBlueprint.MaxLinkTypes + 1, i => new()
            {
                Key = $"l{i}", Name = "L", Forward = "a", Reverse = "b",
                Pairs = i == 0 ? Many<LinkPairBlueprint?>(StructureBlueprint.MaxPairs + 1, p => new() { From = $"t{p}" }) : null,
            }),
        }.Build();

        Assert.False(result.IsValid);
        var tooMany = result.Errors.Where(i => i.Code == BlueprintCodes.TooMany).Select(i => i.Message).ToList();
        foreach (var what in new[] { "views", "item types", "contains rules", "link types", "link pairs" })
        {
            Assert.Contains(tooMany, m => m.Contains(what, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Limits_themselves_are_allowed_W_14_12()
    {
        var result = new StructureBlueprint
        {
            Name = new string('n', StructureBlueprint.MaxNameLength),
            Views = [.. Enumerable.Range(0, StructureBlueprint.MaxViews).Select(i => new ViewBlueprint { Key = $"v{i}", Name = "V" })],
            ItemTypes = [.. Enumerable.Range(0, StructureBlueprint.MaxItemTypes)
                .Select(i => new ItemTypeBlueprint { Key = $"t{i}", Name = "T", Plural = "Ts", View = "v0" })],
        }.Build();

        Assert.True(result.IsValid, All(result));
    }

    [Fact]
    public void Long_names_and_labels_are_refused_W_14_12()
    {
        var long101 = new string('x', 101);
        var result = new StructureBlueprint
        {
            Name = long101,
            Description = new string('d', StructureBlueprint.MaxDescriptionLength + 1),
            Views = [new() { Key = "v", Name = long101 }],
            ItemTypes = [new() { Key = "t", Name = long101, Plural = long101, View = "v", NewName = long101 }],
            Contains = [new() { Parent = "t", Child = "t", CreateLabel = long101 }],
            LinkTypes = [new() { Key = "l", Name = long101, Forward = long101, Reverse = long101 }],
        }.Build();

        Assert.Equal(10, result.Errors.Count(i => i.Code == BlueprintCodes.TooLong));
    }

    [Fact]
    public void All_problems_are_reported_together_W_14_12()
    {
        var result = new StructureBlueprint
        {
            Views = [new() { Key = "v", Name = "V", Kind = "grid" }, null],
            ItemTypes =
            [
                new() { Key = "a", Name = "A", Plural = "As", View = "nowhere", Dates = "often", ManuscriptRole = "Chapter" },
                new() { Key = "a", Name = "A", View = "v", Color = "red" },
                new() { Name = "No key" },
                null,
            ],
            Contains = [new() { Parent = "a", Child = "ghost", Show = "popup", Order = "random" }, new(), null],
            LinkTypes = [new() { Key = "l", Name = "L\nx", Pairs = [new() { From = "ghost2" }, null] }, null],
        }.Build();

        Assert.False(result.IsValid);
        Assert.Null(result.Structure);
        var messages = All(result);
        foreach (var expected in new[]
        {
            "no name", "'grid'", "'often'", "'Chapter'", "'popup'", "'random'", "'nowhere'", "'ghost'", "'ghost2'", "'red'",
            "More than one node type has the key 'a'", "entry 3 of the item types is missing", "Entry 2 of the views",
            "Entry 4 of the item types", "Entry 3 of the contains rules", "parent of entry 2", "Entry 2 of the link types",
            "Entry pair 2", "control character", "plural name", "forward label",
        })
        {
            Assert.Contains(expected, messages, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Validator_errors_and_warnings_are_reported_W_14_12()
    {
        var orphan = (Small() with { ItemTypes = [.. Small().ItemTypes!, new() { Key = "lost", Name = "Lost", Plural = "Lost" }] }).Build();
        Assert.Contains(orphan.Errors, i => i.Code == Codes.Unreachable);

        var blueprint = Small();
        var flat = (blueprint with
        {
            Views = [new() { Key = "books", Name = "Books", Kind = "list" }],
            Contains = [new() { Parent = "case", Child = "text" }],
        }).Build();
        Assert.True(flat.IsValid, All(flat));
        Assert.Equal(Codes.NestedWithoutTree, Assert.Single(flat.Warnings).Code);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"views":null,"itemTypes":null,"contains":null,"linkTypes":null}""")]
    [InlineData("""{"views":[null],"itemTypes":[{}],"contains":[{}],"linkTypes":[{"pairs":[null]}]}""")]
    [InlineData("""{"linkTypes":[{"key":"l","pairs":[{}]},{"key":"l"}],"itemTypes":[{"key":"","view":""},{"key":"a","view":""}]}""")]
    public void Build_never_throws_on_bad_input_W_14_12(string json)
    {
        var result = StructureJson.DeserializeBlueprint(json).Build();

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Unknown_fields_are_not_silently_dropped_W_14_12() =>
        Assert.Throws<JsonException>(() => StructureJson.DeserializeBlueprint("""{"name":"x","systemKey":"universe"}"""));

    [Fact]
    public void Outline_describes_tabs_contents_and_links_W_14_12()
    {
        var outline = StructureOutline.Write(Small().Build().Structure!);

        Assert.Equal(
            "Tabs:\n- Books (tree)\n  - Case (has a time period)\n    - Text (has a page, opened with the Edit button, only one per Case, created automatically)\n"
            + "\nPlanning documents can be added to: the universe, Case.\n"
            + "\nLinks:\n- Related (related to): Case <-> Case\n",
            outline);
    }

    [Fact]
    public void Outline_lists_shared_and_self_containing_types_once_W_14_12()
    {
        var outline = StructureOutline.Write(BuiltInTemplates.History.Structure);

        Assert.Contains("contents listed elsewhere", outline, StringComparison.Ordinal);
        Assert.Contains("Member of (member of / members), dated: Person -> Faction", outline, StringComparison.Ordinal);
    }
}
