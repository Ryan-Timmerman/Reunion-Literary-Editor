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
internal sealed partial class StructureJsonContext : JsonSerializerContext;
