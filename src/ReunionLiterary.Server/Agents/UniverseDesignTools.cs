using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Agents;

public sealed record AgentDesignTemplate(string Name, string Description, StructureBlueprint Design);

public sealed record AgentDesignStart(string Guide, IReadOnlyList<AgentDesignTemplate> Templates);

/// <summary>A save's answer: with <see cref="Saved"/> false, only <see cref="Problems"/> is set and nothing was stored.</summary>
public sealed record AgentDesignSave(
    bool Saved, Guid? DesignId, int? Version, string? Outline, IReadOnlyList<string> Warnings, IReadOnlyList<string> Problems,
    string? Link, string? WhereToFind);

public sealed record AgentDesignSummary(Guid DesignId, string Name, string Description, int Version, DateTime UpdatedAt, bool Used);

public sealed record AgentDesigns(IReadOnlyList<AgentDesignSummary> Designs, bool Truncated);

public sealed record AgentDesign(
    Guid DesignId, int Version, bool Used, StructureBlueprint Design, string Outline, string Link, string WhereToFind);

/// <summary>
/// The tools that design a universe's structure with a person (W-14.12). They save proposals in the person's own account and never
/// create a universe or change one: a person does that. The server's agent switch is checked on every call, as no universe is involved.
/// </summary>
[McpServerToolType]
public sealed class UniverseDesignTools(
    StructureDesignService designs,
    ServerSettingsService serverSettings,
    AgentToolRunner runner,
    IHttpContextAccessor http)
{
    /// <summary>The most characters of JSON a design may be: well above the largest the count limits allow.</summary>
    public const int MaxDesignLength = 256 * 1024;

    internal const string SaveTool = "save_universe_design";

    private const string WhereToFind =
        "Without the link: in the app, open the New universe panel and choose the design under \"Start from\".";

    private const string SwitchOff = "Agent access is turned off on this server, so designs aren't available. An administrator can turn it on.";

    [McpServerTool(Name = "start_universe_design", ReadOnly = true),
     Description("Call this first when a person wants help designing a new universe: how to interview them, the design format, and the "
        + "built-in templates as ready-made designs to start from.")]
    public Task<AgentDesignStart> StartAsync(CancellationToken ct = default) => RunAsync(async () =>
        new AgentDesignStart(
            UniverseDesignPrompts.Guide,
            [.. BuiltInTemplates.All.Select(t => new AgentDesignTemplate(
                t.Name, t.Description, StructureBlueprint.FromStructure(t.Structure, t.Name, t.Description)))]), ct);

    [McpServerTool(Name = SaveTool, Destructive = true),
     Description("Saves a design for the person to review and create a universe from (only they can). Show them the outline and get a yes "
        + "first. With designId and expectedVersion it replaces that design. If \"saved\" is false nothing was stored: fix every problem.")]
    public Task<AgentDesignSave> SaveAsync(
        JsonElement? design = null,
        JsonElement? designId = null,
        JsonElement? expectedVersion = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var blueprint = ReadDesign(design);
        var id = ReadId(designId);
        var version = ReadVersion(expectedVersion);
        if (id is not null && version is null)
        {
            throw new McpException("Replacing a design needs expectedVersion: the version you last got of it.");
        }
        DesignSaveResult result;
        try
        {
            result = await designs.SaveAsync(blueprint, id, version, ct);
        }
        catch (DataException ex) when (ex.Code == DataErrorCode.Conflict)
        {
            throw new McpException(ex.Message + " get_universe_design gives the current design and version.");
        }

        var warnings = result.Issues.Where(i => i.Severity == IssueSeverity.Warning).Select(i => i.Message).ToList();
        var problems = result.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => i.Message).ToList();
        return result.Design is { } saved
            ? new AgentDesignSave(true, saved.Info.Id, saved.Info.Version, StructureOutline.Write(saved.Structure), warnings, problems,
                Link(saved.Info.Id), WhereToFind)
            : new AgentDesignSave(false, null, null, null, warnings, problems, null, null);
    }, ct);

    [McpServerTool(Name = "list_universe_designs", ReadOnly = true),
     Description("The person's saved designs, newest first, and whether a universe has been made from each. \"truncated\" is true if there are more.")]
    public Task<AgentDesigns> ListAsync(CancellationToken ct = default) => RunAsync(async () =>
    {
        var max = await serverSettings.GetNumberAsync(ServerSettingKeys.AgentMaxItems, ct);
        var all = await designs.ListAsync(ct);
        return new AgentDesigns(
            [.. all.Take(max).Select(d => new AgentDesignSummary(d.Id, d.Name, d.Description, d.Version, d.UpdatedAt, d.UsedAt is not null))],
            all.Count > max);
    }, ct);

    [McpServerTool(Name = "get_universe_design", ReadOnly = true),
     Description("One saved design, in the format save_universe_design takes, to continue working on it.")]
    public Task<AgentDesign> GetAsync(
        [Description("The design's ID, from list_universe_designs.")] string designId,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var id = Guid.TryParse(designId, out var parsed) ? parsed : throw new McpException("designId must be a design's ID (a UUID).");
        var found = await designs.GetAsync(id, ct);
        return new AgentDesign(
            found.Info.Id, found.Info.Version, found.Info.UsedAt is not null,
            StructureBlueprint.FromStructure(found.Structure, found.Info.Name, found.Info.Description),
            StructureOutline.Write(found.Structure), Link(found.Info.Id), WhereToFind);
    }, ct);

    /// <summary>
    /// Gives <see cref="SaveTool"/> its input schema. Its parameters are raw JSON so that every mistake can be answered clearly, which
    /// would leave a model with no schema to follow.
    /// </summary>
    internal static void DescribeInput(McpServerOptions options)
    {
        if (options.ToolCollection?.TryGetPrimitive(SaveTool, out var tool) is not true)
        {
            return;
        }

        var blueprint = JsonNode.Parse(AIJsonUtilities.CreateJsonSchema(typeof(StructureBlueprint), serializerOptions: StructureJson.Options).GetRawText())!;
        Annotate(blueprint.AsObject());
        blueprint["description"] = "The design (format: start_universe_design).";
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["design"] = blueprint,
                ["designId"] = new JsonObject { ["type"] = "string", ["description"] = "The design to replace; omit for a new one." },
                ["expectedVersion"] = new JsonObject
                {
                    ["type"] = "integer", ["description"] = "The version you last got of the design you are replacing.",
                },
            },
            ["required"] = new JsonArray("design"),
        };
        using var document = JsonDocument.Parse(schema.ToJsonString());
        tool!.ProtocolTool.InputSchema = document.RootElement.Clone();
    }

    // What the generated schema can't know: which fields a design can't do without, and the words each choice takes. Every record
    // field is nullable so that Build() can report all mistakes at once, which leaves the generator nothing to go on.
    private static void Annotate(JsonObject design)
    {
        Require(design, "name");

        var view = Entry(design, "views");
        Require(view, "key", "name");
        Choose<ViewKind>(view, "kind", "tree (default): nested outline; tabbedLists: a list per type; list: one plain list.");

        var type = Entry(design, "itemTypes");
        Require(type, "key", "name", "plural");
        Describe(type, "view", "Key of the tab where these sit at the top level; omit for types only inside others.");
        Choose<NodeDateMode>(type, "dates", "none (default), a single date, or a start and optional end.");
        Choose<ManuscriptRole>(type, "manuscriptRole", "What the type is in an exported manuscript; none by default.");

        var contains = Entry(design, "contains");
        Require(contains, "parent", "child");
        Choose<ChildDisplay>(contains, "show", "How the child appears under the parent; nested by default.");
        Choose<ChildOrdering>(contains, "order", "manual (default), alphabetical, or byDate (the child needs dates).");

        var link = Entry(design, "linkTypes");
        Require(link, "key", "name", "forward");
        Describe(link, "reverse", "Required unless directional is false.");
    }

    private static JsonObject Entry(JsonObject schema, string list) => schema["properties"]![list]!["items"]!.AsObject();

    private static JsonObject Field(JsonObject schema, string name) => schema["properties"]![name]!.AsObject();

    private static void Require(JsonObject schema, params string[] fields)
    {
        schema["required"] = new JsonArray([.. fields.Select(f => (JsonNode)f)]);
        foreach (var field in fields)
        {
            Field(schema, field)["type"] = "string";
        }
    }

    private static void Describe(JsonObject schema, string field, string description) => Field(schema, field)["description"] = description;

    // A plain string type: some clients reject a null among the choices, and leaving the field out says the same.
    private static void Choose<T>(JsonObject schema, string field, string description)
        where T : struct, Enum
    {
        Field(schema, field)["type"] = "string";
        Field(schema, field)["enum"] = new JsonArray([.. Enum.GetNames<T>().Select(n => (JsonNode)JsonNamingPolicy.CamelCase.ConvertName(n))]);
        Describe(schema, field, description);
    }

    private static StructureBlueprint ReadDesign(JsonElement? design)
    {
        if (design is not { ValueKind: JsonValueKind.Object } value)
        {
            throw new McpException(design is null
                ? "Give the design: a JSON object in the format start_universe_design describes."
                : "design must be a JSON object, not text or a list.");
        }

        var json = value.GetRawText();
        if (json.Length > MaxDesignLength)
        {
            throw new McpException($"The design is too large: at most {MaxDesignLength} characters of JSON.");
        }

        try
        {
            return StructureJson.DeserializeBlueprint(json);
        }
        catch (JsonException ex)
        {
            // Its message names .NET types; the path is what the agent needs.
            throw new McpException(
                $"The design isn't in the expected format at {ex.Path ?? "$"}: there is a field that isn't part of the format, or a value "
                + "of the wrong JSON type. See start_universe_design.");
        }
    }

    private static Guid? ReadId(JsonElement? value) => value switch
    {
        null or { ValueKind: JsonValueKind.Null } => null,
        { ValueKind: JsonValueKind.String } v when Guid.TryParse(v.GetString(), out var id) => id,
        _ => throw new McpException("designId must be a design's ID (a UUID), or left out for a new design."),
    };

    private static int? ReadVersion(JsonElement? value) => value switch
    {
        null or { ValueKind: JsonValueKind.Null } => null,
        { ValueKind: JsonValueKind.Number } v when v.TryGetInt32(out var number) => number,
        _ => throw new McpException("expectedVersion must be a whole number."),
    };

    private string Link(Guid designId)
    {
        var request = http.HttpContext!.Request;
        return $"{request.Scheme}://{request.Host}{request.PathBase}/?design={designId:D}";
    }

    // The switch is checked here for every tool: start_universe_design reads no design, so the service never sees it. A refusal the
    // service makes (a read-only token saving) says why itself.
    private Task<T> RunAsync<T>(Func<Task<T>> tool, CancellationToken ct) => runner.RunAsync(
        async () =>
        {
            if (!await serverSettings.GetBoolAsync(ServerSettingKeys.AllowAgentAccess, ct))
            {
                throw new McpException(SwitchOff);
            }

            return await tool();
        },
        ex => ex.Message);
}
