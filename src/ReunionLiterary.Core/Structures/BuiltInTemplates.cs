using System.Text.Json;

namespace ReunionLiterary.Core.Structures;

/// <summary>
/// A template that ships with the app (A.9), written to <c>UniverseTemplates</c> on startup.
/// Its <c>Id</c> is fixed and well known, so app updates find and refresh the stored row.
/// </summary>
public sealed record BuiltInTemplate(Guid Id, string Key, string Name, string Description, UniverseStructure Structure);

/// <summary>The built-in templates, loaded from the JSON files embedded in this assembly.</summary>
public static class BuiltInTemplates
{
    public const string TrwEdit3ClassicKey = "trwedit3Classic";
    public const string BlankKey = "blank";
    public const string HistoryKey = "history";

    // Never change these: stored template rows are matched by them.
    public static readonly Guid TrwEdit3ClassicId = new("0193f0a0-0000-7000-8000-000000000001");
    public static readonly Guid BlankId = new("0193f0a0-0000-7000-8000-000000000002");
    public static readonly Guid HistoryId = new("0193f0a0-0000-7000-8000-000000000003");

    private static readonly Lazy<IReadOnlyList<BuiltInTemplate>> s_all = new(LoadAll);

    /// <summary>TRWEdit3 Classic: reproduces TRWEdit3's layout; the importer always uses it.</summary>
    public static BuiltInTemplate TrwEdit3Classic => Get(TrwEdit3ClassicKey);

    /// <summary>Blank: a starting point for building a structure in Advanced settings.</summary>
    public static BuiltInTemplate Blank => Get(BlankKey);

    /// <summary>History and Politics: people, factions and places, and a dated timeline of campaigns and events.</summary>
    public static BuiltInTemplate History => Get(HistoryKey);

    public static IReadOnlyList<BuiltInTemplate> All => s_all.Value;

    public static BuiltInTemplate Get(string key) =>
        All.FirstOrDefault(t => t.Key == key) ?? throw new KeyNotFoundException($"No built-in template '{key}'.");

    private static IReadOnlyList<BuiltInTemplate> LoadAll() =>
    [
        Load(TrwEdit3ClassicId, TrwEdit3ClassicKey),
        Load(BlankId, BlankKey),
        Load(HistoryId, HistoryKey),
    ];

    private static BuiltInTemplate Load(Guid id, string key)
    {
        var resource = $"ReunionLiterary.Core.Templates.{key}.json";
        using var stream = typeof(BuiltInTemplates).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded template '{resource}' is missing.");
        var file = JsonSerializer.Deserialize(stream, StructureJson.TemplateFileInfo)
            ?? throw new InvalidOperationException($"Embedded template '{resource}' is empty.");
        return new BuiltInTemplate(id, key, file.Name, file.Description, file.Structure);
    }

}

/// <summary>An embedded template file: the template's display text plus its structure.</summary>
internal sealed record TemplateFile(string Name, string Description, UniverseStructure Structure);
