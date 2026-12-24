using System.Text.Json.Nodes;
using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Tests.Structures;

/// <summary>
/// What a small model actually sent when it designed a universe (W-14.13): five attempts, of which only the last was accepted then.
/// </summary>
public sealed class BlueprintInputTests
{
    private const string Accepted = """
        {
          "name": "Custom Fiction Universe",
          "views": [
            { "key": "textLibrary", "name": "Text Library", "kind": "tree" },
            { "key": "referenceTopics", "name": "Reference Topics", "kind": "tabbedLists", "filterLinkType": "appearsIn" }
          ],
          "itemTypes": [
            { "key": "series", "name": "Series", "plural": "Series", "view": "textLibrary", "manuscriptRole": "manuscript" },
            { "key": "book", "name": "Book", "plural": "Books", "manuscriptRole": "chapter" },
            { "key": "chapter", "name": "Chapter", "plural": "Chapters", "manuscriptRole": "section" },
            { "key": "scene", "name": "Scene", "plural": "Scenes", "manuscriptRole": "text", "hasDocument": true },
            { "key": "person", "name": "Person", "plural": "People", "view": "referenceTopics", "dates": "period" }
          ],
          "contains": [
            { "parent": "universe", "child": "series", "show": "nested" },
            { "parent": "series", "child": "book" },
            { "parent": "book", "child": "chapter" },
            { "parent": "chapter", "child": "scene", "show": "editButton", "createAutomatically": true }
          ],
          "linkTypes": [
            { "key": "appearsIn", "name": "Appears in", "forward": "appears in", "reverse": "features",
              "pairs": [ { "from": "person", "to": "book" } ] }
          ]
        }
        """;

    private static JsonObject Design() => JsonNode.Parse(Accepted)!.AsObject();

    private static JsonObject Type(JsonObject design, int index) => design["itemTypes"]![index]!.AsObject();

    private static void UseTypeId(JsonNode entry)
    {
        var fields = entry.AsObject();
        var key = fields["key"]!.GetValue<string>();
        fields.Remove("key");
        fields["typeId"] = key;
    }

    private static void Accepts(JsonObject design)
    {
        var (blueprint, problems) = BlueprintInput.Read(design.ToJsonString());

        Assert.Empty(problems);
        var built = blueprint!.Build();
        Assert.True(built.IsValid, string.Join("; ", built.Issues.Select(i => i.Message)));
    }

    [Fact]
    public void TypeId_for_key_and_null_in_quotes_are_accepted_W_14_13()
    {
        var design = Design();
        foreach (var entry in design["itemTypes"]!.AsArray().Concat(design["linkTypes"]!.AsArray()))
        {
            UseTypeId(entry!);
        }

        foreach (var index in new[] { 1, 2, 3 })
        {
            Type(design, index)["view"] = "null";
        }

        Accepts(design);
    }

    [Fact]
    public void A_field_on_the_wrong_entry_is_named_with_where_it_belongs_W_14_13()
    {
        var design = Design();
        Type(design, 3)["createAutomatically"] = true;

        var (blueprint, problems) = BlueprintInput.Read(design.ToJsonString());

        Assert.Null(blueprint);
        var problem = Assert.Single(problems);
        Assert.StartsWith("$.itemTypes[3].createAutomatically: ", problem, StringComparison.Ordinal);
        Assert.Contains("belongs on a contains rule. Remove it here.", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_format_problem_is_reported_at_once_W_14_13()
    {
        var design = Design();
        Type(design, 0)["colour"] = "red";
        Type(design, 3)["hasDocument"] = "true";
        design["linkTypes"]![0]!["pairs"] = "none";
        design["views"]![0]!["name"] = 5;

        var (_, problems) = BlueprintInput.Read(design.ToJsonString());

        Assert.Equal(
            ["$.views[0].name", "$.itemTypes[0].colour", "$.itemTypes[3].hasDocument", "$.linkTypes[0].pairs"],
            problems.Select(p => p[..p.IndexOf(':', StringComparison.Ordinal)]));
    }

    [Fact]
    public void An_empty_link_end_is_not_read_as_any_type_W_14_13()
    {
        var design = Design();
        design["linkTypes"]![0]!["pairs"]![0]!["to"] = "";

        var (blueprint, _) = BlueprintInput.Read(design.ToJsonString());

        Assert.False(blueprint!.Build().IsValid);
    }

    [Fact]
    public void A_view_that_does_not_exist_is_answered_with_the_views_there_are_W_14_13()
    {
        var design = Design();
        Type(design, 1)["view"] = "nowhere";

        var message = Assert.Single(BlueprintInput.Read(design.ToJsonString()).Design!.Build().Errors).Message;

        Assert.Contains("textLibrary, referenceTopics", message, StringComparison.Ordinal);
        Assert.Contains("Leave view out", message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_outline_says_when_a_parent_can_hold_only_one_W_14_13()
    {
        var structure = BlueprintInput.Read(Accepted).Design!.Build().Structure!;

        Assert.Contains("only one per Chapter", StructureOutline.Write(structure), StringComparison.Ordinal);
    }

    [Fact]
    public void The_fields_known_here_are_the_records_fields_W_14_13()
    {
        foreach (var (shape, record) in new[]
        {
            ("the design", typeof(StructureBlueprint)), ("a view", typeof(ViewBlueprint)), ("an item type", typeof(ItemTypeBlueprint)),
            ("a contains rule", typeof(ContainmentBlueprint)), ("a link type", typeof(LinkTypeBlueprint)), ("a link pair", typeof(LinkPairBlueprint)),
        })
        {
            var names = record.GetProperties().Where(p => p.SetMethod is not null)
                .Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]);
            Assert.Equal(names.Order(StringComparer.Ordinal), BlueprintInput.FieldNames[shape].Order(StringComparer.Ordinal));
        }
    }
}
