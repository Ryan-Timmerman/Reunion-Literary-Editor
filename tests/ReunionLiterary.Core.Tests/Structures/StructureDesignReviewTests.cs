using System.Text;
using System.Text.Json;
using ReunionLiterary.Core.Structures;
using Codes = ReunionLiterary.Core.Structures.StructureValidator.Codes;

namespace ReunionLiterary.Core.Tests.Structures;

// What a design may hold and how it is shown (W-14.12): the cases the review of the designer found.
public class StructureDesignReviewTests
{
    private static StructureBlueprint Small() => new()
    {
        Name = "Harbor",
        Views = [new() { Key = "books", Name = "Books" }],
        ItemTypes =
        [
            new() { Key = "case", Name = "Case", Plural = "Cases", View = "books" },
            new() { Key = "note", Name = "Note", Plural = "Notes", HasDocument = true },
        ],
        Contains = [new() { Parent = "case", Child = "note", Show = "documentsPanel" }],
    };

    private static string All(BlueprintBuildResult result) => string.Join("; ", result.Issues.Select(i => i.Message));

    // The app lists only types with a view at the top level, and shows no documents panel for the universe itself.
    [Theory]
    [InlineData("nested", false)]
    [InlineData("documentsPanel", true)]
    [InlineData("editButton", true)]
    [InlineData("hidden", false)]
    public void A_type_without_a_view_cannot_be_put_under_the_universe_W_14_12(string show, bool hasDocument)
    {
        var design = Small() with
        {
            ItemTypes = [.. Small().ItemTypes!, new() { Key = "ghost", Name = "Ghost", Plural = "Ghosts", HasDocument = hasDocument }],
            Contains = [.. Small().Contains!, new() { Parent = "universe", Child = "ghost", Show = show }],
        };

        var result = design.Build();

        Assert.False(result.IsValid);
        Assert.Contains("'ghost'", All(result), StringComparison.Ordinal);
        Assert.Contains("view", All(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("documentsPanel")]
    [InlineData("editButton")]
    [InlineData("hidden")]
    public void A_type_in_a_view_is_shown_nested_under_the_universe_W_14_12(string show)
    {
        var design = Small() with { Contains = [.. Small().Contains!, new() { Parent = "universe", Child = "case", Show = show }] };

        var result = design.Build();

        Assert.False(result.IsValid);
        Assert.Contains("nested", All(result), StringComparison.Ordinal);
    }

    [Fact]
    public void The_outline_accounts_for_every_type_W_14_12()
    {
        var structure = Small().Build().Structure!;
        var extra = structure.NodeTypes.Single(t => t.Key == "note");
        structure = structure with
        {
            NodeTypes = [.. structure.NodeTypes, extra with { Key = "bible", Name = "Bible" }, extra with { Key = "c", Name = "Circle" },
                extra with { Key = "d", Name = "Dot" }],
            ChildRules = [.. structure.ChildRules,
                new() { ParentKey = "universe", ChildKey = "bible", ChildDisplay = ChildDisplay.DocumentsPanel },
                new() { ParentKey = "c", ChildKey = "d" }, new() { ParentKey = "d", ChildKey = "c" }],
        };

        var outline = StructureOutline.Write(structure);

        var rest = outline[outline.IndexOf("Not in any tab:", StringComparison.Ordinal)..];
        Assert.Contains("- Bible", rest, StringComparison.Ordinal);
        Assert.Contains("- Circle", rest, StringComparison.Ordinal);
        Assert.Contains("- Dot", rest, StringComparison.Ordinal);
        Assert.DoesNotContain("- Case", rest, StringComparison.Ordinal);
        Assert.DoesNotContain("Not in any tab", StructureOutline.Write(Small().Build().Structure!), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("name", "a\0b")]
    [InlineData("name", "a\nb")]
    [InlineData("name", "a\tb")]
    [InlineData("description", "a\0b")]
    [InlineData("description", "a\u0007b")]
    [InlineData("name", "a^b")]
    [InlineData("name", "ab~")]
    [InlineData("description", "a~b")]
    [InlineData("type", "a^b")]
    [InlineData("view", "a^")]
    [InlineData("label", "a^b")]
    public void Text_that_cannot_be_stored_is_refused_W_14_12(string where, string marked)
    {
        // Attribute strings are stored as UTF-8, which can't hold half a surrogate pair: ^ and ~ stand for a lone high and low one.
        var text = marked.Replace('^', '\ud800').Replace('~', '\udc00');
        var design = where switch
        {
            "name" => Small() with { Name = text },
            "description" => Small() with { Description = text },
            "type" => Small() with { ItemTypes = [Small().ItemTypes![0]! with { Plural = text }, Small().ItemTypes![1]] },
            "view" => Small() with { Views = [new() { Key = "books", Name = text }] },
            _ => Small() with { Contains = [Small().Contains![0]! with { CreateLabel = text }] },
        };

        Assert.False(design.Build().IsValid);
    }

    [Fact]
    public void Line_breaks_and_tabs_are_fine_in_a_description_and_pairs_in_any_text_W_14_12()
    {
        var result = (Small() with { Name = "Saga \U0001F600", Description = "one\r\ntwo\tthree \U0001F600" }).Build();

        Assert.True(result.IsValid, All(result));
    }

    [Theory]
    [InlineData("""{ "name": "a", "name": "b" }""")]
    [InlineData("""{ "name": "a", "Name": "b" }""")]
    [InlineData("""{ "views": [], "views": [] }""")]
    [InlineData("""{ "views": [ { "key": "a", "key": "b" } ] }""")]
    public void Duplicate_properties_are_refused_in_blueprints_and_design_files_W_14_12(string design)
    {
        Assert.Throws<JsonException>(() => StructureJson.DeserializeBlueprint(design));
        var read = Read($$"""{ "format": "reunion-structure", "version": 1, "design": {{design}} }""");
        Assert.Contains("expected format", Assert.Single(read.Problems), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "format": "reunion-structure", "version": 1, "\ud800ormat": 1 }""")]
    [InlineData("""{ "format": "\ud800", "version": 1 }""")]
    [InlineData("""{ "format": "reunion-structure", "version": 1, "design": { "\ud800x": 1 } }""")]
    [InlineData("""{ "format": "reunion-structure", "version": 1, "design": { "name": "a\ud800" } }""")]
    public void A_broken_surrogate_anywhere_in_a_file_gets_a_message_not_an_exception_W_14_12(string json)
    {
        var read = Read(json);

        Assert.False(read.IsValid);
        Assert.NotEmpty(read.Problems);
    }

    [Theory]
    [InlineData("a-c d-c c-d")]
    [InlineData("c-d d-c a-c")]
    [InlineData("a-c c-d d-c")]
    [InlineData("d-c a-c c-d")]
    public void A_nesting_loop_reached_from_a_tree_tab_gives_no_warning_whatever_the_rule_order_W_14_12(string rules)
    {
        static ItemTypeBlueprint Type(string key, string? view) => new() { Key = key, Name = key, Plural = key, View = view };
        var design = new StructureBlueprint
        {
            Name = "n",
            Views = [new() { Key = "v", Name = "V" }],
            ItemTypes = [Type("a", "v"), Type("c", null), Type("d", null)],
            Contains = [.. rules.Split(' ').Select(r => new ContainmentBlueprint { Parent = r[..1], Child = r[2..] })],
        };

        var result = design.Build();

        Assert.True(result.IsValid, All(result));
        Assert.DoesNotContain(result.Issues, i => i.Code == Codes.NestedWithoutTree);
    }

    [Theory]
    [InlineData("\\u0000")]
    [InlineData("\\ud800")]
    public void Text_that_cannot_be_stored_is_refused_in_a_file_W_14_12(string escape)
    {
        var read = Read($$"""{ "format": "reunion-structure", "version": 1, "design": { "name": "n", "description": "a{{escape}}b" } }""");

        Assert.False(read.IsValid);
        Assert.NotEmpty(read.Problems);
    }

    private static DesignFileResult Read(string json) => StructureDesignFile.Read(Encoding.UTF8.GetBytes(json));
}
