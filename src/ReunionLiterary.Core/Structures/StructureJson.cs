using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// The JSON form of a <see cref="UniverseStructure"/> (<c>UniverseTemplates.Definition</c>, A.12):
/// camelCase names, enums as camelCase strings, nulls left out. Uses source-generated metadata,
/// so it works in trimmed (MAUI, Android) builds.
/// </summary>
public static class StructureJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonTypeInfo<UniverseStructure> StructureInfo =>
        Options.GetTypeInfo<UniverseStructure>();

    internal static JsonTypeInfo<TemplateFile> TemplateFileInfo =>
        Options.GetTypeInfo<TemplateFile>();

    public static string Serialize(UniverseStructure structure) => JsonSerializer.Serialize(structure, StructureInfo);

    /// <exception cref="JsonException">The JSON isn't a valid definition.</exception>
    public static UniverseStructure Deserialize(string json) =>
        JsonSerializer.Deserialize(json, StructureInfo) ?? throw new JsonException("The definition is empty.");

    // What agents and files send is untrusted, so a property given twice is refused rather than the last one winning. Stored templates
    // and structures are read as before.
    private static readonly Lazy<JsonSerializerOptions> Strict = new(() => new(Options) { AllowDuplicateProperties = false });

    private static JsonTypeInfo<StructureBlueprint> BlueprintInfo =>
        Strict.Value.GetTypeInfo<StructureBlueprint>();

    public static string Serialize(StructureBlueprint blueprint) => JsonSerializer.Serialize(blueprint, BlueprintInfo);

    /// <exception cref="JsonException">The JSON isn't shaped like a blueprint. Values are checked by <see cref="StructureBlueprint.Build"/>.</exception>
    public static StructureBlueprint DeserializeBlueprint(string json) =>
        ReadUntrusted(json, BlueprintInfo) ?? throw new JsonException("The blueprint is empty.");

    // The serializer reports half a surrogate pair in a property name or text as an invalid operation, not as bad JSON.
    private static T? ReadUntrusted<T>(string json, JsonTypeInfo<T> info)
    {
        try
        {
            return JsonSerializer.Deserialize(json, info);
        }
        catch (InvalidOperationException ex)
        {
            throw new JsonException("The JSON holds a broken character.", ex);
        }
    }

    private static JsonTypeInfo<StructureDesignFile> DesignFileInfo =>
        Strict.Value.GetTypeInfo<StructureDesignFile>();

    public static string Serialize(StructureDesignFile file) => JsonSerializer.Serialize(file, DesignFileInfo);

    /// <exception cref="JsonException">The JSON isn't shaped like a design file.</exception>
    public static StructureDesignFile DeserializeDesignFile(string json) =>
        ReadUntrusted(json, DesignFileInfo) ?? throw new JsonException("The file is empty.");

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true,
            TypeInfoResolver = StructureJsonContext.Default,
        };
        options.Converters.Add(new JsonStringEnumConverter<ViewKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ManuscriptRole>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ChildOrdering>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        // Written as text like the other enums; a number, which templates saved before this was added hold, is still read.
        options.Converters.Add(new JsonStringEnumConverter<NodeDateMode>(JsonNamingPolicy.CamelCase, allowIntegerValues: true));
        options.Converters.Add(new JsonStringEnumConverter<ChildDisplay>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<Tags.TagShape>(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}

[JsonSerializable(typeof(UniverseStructure))]
[JsonSerializable(typeof(TemplateFile))]
[JsonSerializable(typeof(StructureBlueprint))]
[JsonSerializable(typeof(StructureDesignFile))]
internal sealed partial class StructureJsonContext : JsonSerializerContext;
