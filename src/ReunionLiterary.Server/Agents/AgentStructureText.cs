using ModelContextProtocol;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Agents;

/// <summary>
/// A universe's types in the words the tools use (W-14.13): finding one by key, name or ID, saying what goes where, and refusing a
/// placement in a way that names the items and says what would work.
/// </summary>
internal static class AgentStructureText
{
    private const string PlanningDocumentKey = "planningDocument";

    public static string TypeName(this UniverseStructureRows rows, Guid typeId) => rows.NodeTypes.FirstOrDefault(t => t.Id == typeId)?.Name ?? "";

    /// <summary>The universe itself first, then the story types as the app orders them, then planning documents, which hold nothing.</summary>
    public static IReadOnlyList<NodeTypeInfo> LiveTypes(this UniverseStructureRows rows) =>
    [
        .. rows.NodeTypes.Where(t => !t.IsArchived)
            .OrderBy(t => t.SystemKey == UniverseStructure.UniverseSystemKey ? 0 : t.SystemKey == PlanningDocumentKey ? 2 : 1)
            .ThenBy(t => t.SortOrder),
    ];

    public static IReadOnlyList<NodeTypeInfo> Holds(this UniverseStructureRows rows, Guid parentTypeId) =>
        [.. rows.LiveTypes().Where(t => rows.Rule(parentTypeId, t.Id) is not null)];

    public static IReadOnlyList<NodeTypeInfo> GoesUnder(this UniverseStructureRows rows, Guid childTypeId) =>
        [.. rows.LiveTypes().Where(t => rows.Rule(t.Id, childTypeId) is not null)];

    public static ChildRuleInfo? Rule(this UniverseStructureRows rows, Guid parentTypeId, Guid childTypeId) =>
        rows.ChildRules.FirstOrDefault(r => !r.IsArchived && r.ParentNodeTypeId == parentTypeId && r.ChildNodeTypeId == childTypeId);

    public static string? About(NodeTypeInfo type) => type.SystemKey switch
    {
        UniverseStructure.UniverseSystemKey => "The universe's root item. There is only one.",
        PlanningDocumentKey => "A page of notes attached to an item. It holds nothing: never use it in place of a story item.",
        _ => null,
    };

    /// <summary>The node type an agent named: its ID, its key or, if only one has it, its name.</summary>
    public static Guid ResolveType(this UniverseStructureRows rows, string type) => Resolve(
        type, "item type", [.. rows.LiveTypes().Select(t => (t.Id, t.Key, t.Name))]);

    public static Guid ResolveLinkType(this UniverseStructureRows rows, string type) => Resolve(
        type, "link type", [.. rows.ReferenceTypes.Where(t => !t.IsArchived).Select(t => (t.Id, t.Key, t.Name))]);

    /// <summary>Why <paramref name="childTypeId"/> can't go under this item, and where it can.</summary>
    public static McpException Refusal(this UniverseStructureRows rows, Guid childTypeId, NodeSnapshot parent)
    {
        var child = rows.TypeName(childTypeId);
        var parentType = rows.TypeName(parent.NodeTypeId);
        static string List(IReadOnlyList<NodeTypeInfo> types) => string.Join(", ", types.Select(t => $"{t.Name} (key {t.Key})"));
        var holds = rows.Holds(parent.NodeTypeId);
        var under = rows.GoesUnder(childTypeId);
        return new McpException(
            $"A {child} can't be placed under a {parentType}: '{parent.Name}' (item {parent.NodeId}) is a {parentType}. "
            + (holds.Count == 0 ? $"A {parentType} holds nothing. " : $"A {parentType} holds: {List(holds)}. ")
            + (under.Count == 0 ? $"A {child} can't be added anywhere." : $"A {child} goes under: {List(under)}."));
    }

    private static Guid Resolve(string given, string what, IReadOnlyList<(Guid Id, string Key, string Name)> types)
    {
        var text = given.Trim();
        // An unknown ID is left to the data services, which say so.
        if (Guid.TryParse(text, out var id))
        {
            return id;
        }

        foreach (var match in new[]
        {
            types.Where(t => string.Equals(t.Key, text, StringComparison.OrdinalIgnoreCase)).ToList(),
            types.Where(t => string.Equals(t.Name, text, StringComparison.OrdinalIgnoreCase)).ToList(),
        })
        {
            if (match.Count == 1)
            {
                return match[0].Id;
            }
        }

        throw new McpException($"There is no {what} '{(text.Length <= 50 ? text : text[..50])}' here. Use a key or ID from get_structure: "
            + $"{string.Join(", ", types.Select(t => t.Key))}.");
    }
}
