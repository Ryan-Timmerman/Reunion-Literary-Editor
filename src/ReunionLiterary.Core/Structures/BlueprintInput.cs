using System.Text.Json;
using System.Text.Json.Nodes;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// Reads the design an agent sent (W-14.13). Before the strict deserializer it forgives the slips small models make, where what was
/// meant is certain (<c>typeId</c> for <c>key</c>; <c>"null"</c> or <c>""</c> for a field left out), and then reports every field that
/// is unknown or has the wrong kind of value at once, saying what to send instead.
/// </summary>
public static class BlueprintInput
{
    /// <summary>The most format problems one refusal lists.</summary>
    public const int MaxProblems = 20;

    private enum Kind
    {
        Text,
        Flag,
        List,
    }

    // A field: its kind, the shape of a list's entries, and whether "" or "null" in it can only mean that it was left out.
    private sealed record Field(Kind Kind, Shape? Entry = null, bool Blank = false, bool NullText = false);

    private sealed record Shape(string Name, IReadOnlyDictionary<string, Field> Fields, bool Keyed = false);

    private static readonly Field Text = new(Kind.Text);
    private static readonly Field Optional = new(Kind.Text, Blank: true, NullText: true);
    // An empty link end would mean "any type", so only the word "null" is read as left out there.
    private static readonly Field End = new(Kind.Text, NullText: true);
    private static readonly Field Flag = new(Kind.Flag);

    private static readonly Shape View = new("a view", Fields(("key", Text), ("name", Text), ("kind", Optional), ("filterLinkType", Optional)), Keyed: true);

    private static readonly Shape ItemType = new("an item type", Fields(
        ("key", Text), ("name", Text), ("plural", Text), ("view", Optional), ("hasDocument", Flag), ("dates", Optional),
        ("manuscriptRole", Optional), ("color", Optional), ("newName", Optional), ("crossReferences", Flag)), Keyed: true);

    private static readonly Shape Rule = new("a contains rule", Fields(
        ("parent", Text), ("child", Text), ("show", Optional), ("order", Optional), ("createAutomatically", Flag), ("createLabel", Optional)));

    private static readonly Shape Pair = new("a link pair", Fields(("from", End), ("to", End)));

    private static readonly Shape LinkType = new("a link type", Fields(
        ("key", Text), ("name", Text), ("forward", Text), ("reverse", Optional), ("directional", Flag), ("timed", Flag),
        ("pairs", new Field(Kind.List, Pair))), Keyed: true);

    private static readonly Shape Design = new("the design", Fields(
        ("name", Text), ("description", Optional), ("views", new Field(Kind.List, View)), ("itemTypes", new Field(Kind.List, ItemType)),
        ("contains", new Field(Kind.List, Rule)), ("linkTypes", new Field(Kind.List, LinkType)), ("universePlanningDocuments", Flag)));

    private static readonly Shape[] Shapes = [Design, View, ItemType, Rule, LinkType, Pair];

    /// <summary>Every field name of each shape, for the test that keeps them in step with the records.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> FieldNames { get; } =
        Shapes.ToDictionary(s => s.Name, s => (IReadOnlyList<string>)[.. s.Fields.Keys]);

    /// <summary>The design, or the problems with its format; never both. Values are checked by <see cref="StructureBlueprint.Build"/>.</summary>
    public static (StructureBlueprint? Design, IReadOnlyList<string> Problems) Read(string json)
    {
        try
        {
            if (JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonObject root)
            {
                return (null, ["$: the design must be a JSON object."]);
            }

            var problems = new List<string>();
            Check(root, Design, "$", problems);
            return problems.Count > 0 ? (null, problems) : (StructureJson.DeserializeBlueprint(root.ToJsonString()), []);
        }
        // The second is what a property name or text holding half a surrogate pair gives.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            return (null, ["$: the JSON can't be read: a field is given twice, or the text holds a broken character."]);
        }
    }

    private static Dictionary<string, Field> Fields(params (string Name, Field Field)[] fields) =>
        fields.ToDictionary(f => f.Name, f => f.Field, StringComparer.Ordinal);

    private static void Check(JsonObject entry, Shape shape, string path, List<string> problems)
    {
        // What create_item calls a type's ID is what a design calls its key.
        if (shape.Keyed && !entry.ContainsKey("key") && entry.TryGetPropertyValue("typeId", out var typeId))
        {
            entry.Remove("typeId");
            entry["key"] = typeId?.DeepClone();
        }

        foreach (var (name, value) in entry.ToList())
        {
            if (problems.Count >= MaxProblems)
            {
                return;
            }

            var at = $"{path}.{(name.Length <= 50 ? name : name[..50])}";
            if (!shape.Fields.TryGetValue(name, out var field))
            {
                problems.Add($"{at}: {Unknown(name, shape)}");
                continue;
            }

            if (value is null)
            {
                continue;
            }

            var kind = value.GetValueKind();
            switch (field.Kind)
            {
                case Kind.Text when kind != JsonValueKind.String:
                    problems.Add($"{at}: this must be text in quotes.");
                    break;
                case Kind.Text:
                    var text = value.GetValue<string>();
                    if ((field.Blank && text.Length == 0) || (field.NullText && text == "null"))
                    {
                        entry.Remove(name);
                    }

                    break;
                case Kind.Flag when kind is not (JsonValueKind.True or JsonValueKind.False):
                    problems.Add($"{at}: this must be true or false, without quotes.");
                    break;
                case Kind.List when value is not JsonArray:
                    problems.Add($"{at}: this must be a list.");
                    break;
                case Kind.List:
                    var list = (JsonArray)value;
                    for (var i = 0; i < list.Count && problems.Count < MaxProblems; i++)
                    {
                        if (list[i] is JsonObject item)
                        {
                            Check(item, field.Entry!, $"{at}[{i}]", problems);
                        }
                        else if (list[i] is not null)
                        {
                            problems.Add($"{at}[{i}]: this must be an object.");
                        }
                    }

                    break;
            }
        }
    }

    private static string Unknown(string name, Shape shape)
    {
        var owners = Shapes.Where(s => s != shape && s.Fields.ContainsKey(name)).Select(s => s.Name).ToList();
        var known = $"{char.ToUpperInvariant(shape.Name[0])}{shape.Name[1..]} has: {string.Join(", ", shape.Fields.Keys)}.";
        return owners.Count > 0
            ? $"this isn't a field of {shape.Name}; it belongs on {string.Join(" or ", owners)}. Remove it here. {known}"
            : $"there is no such field. Remove it, or use the right name. {known}";
    }
}
