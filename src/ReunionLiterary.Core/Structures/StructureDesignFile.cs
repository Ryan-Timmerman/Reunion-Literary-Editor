using System.Text;
using System.Text.Json;

namespace ReunionLiterary.Core.Structures;

/// <summary>What <see cref="StructureDesignFile.Read"/> found: a usable design, or why there isn't one (never both).</summary>
public sealed record DesignFileResult(
    StructureBlueprint? Design, UniverseStructure? Structure, IReadOnlyList<string> Problems)
{
    public bool IsValid => Structure is not null;
}

/// <summary>
/// A structure design as a file (<c>.reunion-structure.json</c>, W-14.12), for another server or a local app: a marker, a format
/// version and the <see cref="StructureBlueprint"/>. A file comes from anywhere, so reading it applies the same size limits and
/// checks as anything an agent sends.
/// </summary>
public sealed record StructureDesignFile
{
    public const string Marker = "reunion-structure";
    public const int CurrentVersion = 1;
    public const string Extension = ".reunion-structure.json";

    /// <summary>Far above any design within the blueprint's limits.</summary>
    public const int MaxBytes = 256 * 1024;

    private const string NotADesignFile = "That file isn't a Reunion structure design file.";

    public string? Format { get; init; }
    public int? Version { get; init; }
    public StructureBlueprint? Design { get; init; }

    /// <summary>The file's bytes (UTF-8) for <paramref name="design"/>.</summary>
    public static byte[] Write(StructureBlueprint design)
    {
        ArgumentNullException.ThrowIfNull(design);
        return Encoding.UTF8.GetBytes(StructureJson.Serialize(new StructureDesignFile { Format = Marker, Version = CurrentVersion, Design = design }));
    }

    /// <summary>
    /// Reads a file's bytes from <paramref name="source"/>, stopping at <see cref="MaxBytes"/> whatever the size it claimed to have;
    /// null if there is more.
    /// </summary>
    public static async Task<byte[]?> ReadBytesAsync(Stream source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        var buffer = new byte[MaxBytes + 1];
        var length = await source.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
        return length > MaxBytes ? null : buffer[..length];
    }

    /// <summary>Parses and checks a file. Never throws on bad input; an invalid design lists every problem.</summary>
    public static DesignFileResult Read(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxBytes)
        {
            return Refused($"The file is larger than the {MaxBytes / 1024} KB a design file can be.");
        }

        // A reader, so a byte-order mark left by an editor is skipped.
        using var reader = new StreamReader(new MemoryStream(data, writable: false), Encoding.UTF8);
        var json = reader.ReadToEnd();

        // The marker and version first: a newer format may have fields this version would otherwise call wrong.
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || !format.ValueEquals(Marker)
                || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number
                || !version.TryGetDouble(out var number) || number < 1)
            {
                return Refused(NotADesignFile);
            }

            if (number > CurrentVersion)
            {
                return Refused("That file was made by a newer version of Reunion Literary Editor. Update this app to open it.");
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // The second is what a property name or text holding half a surrogate pair gives.
            return Refused("That file isn't a design file: it isn't readable JSON.");
        }

        StructureBlueprint? design;
        try
        {
            design = StructureJson.DeserializeDesignFile(json).Design;
        }
        catch (JsonException)
        {
            return Refused("The design in that file isn't in the expected format.");
        }

        if (design is null)
        {
            return Refused("That file holds no design.");
        }

        var built = design.Build();
        return built.Structure is { } structure
            ? new DesignFileResult(design, structure, [])
            : new DesignFileResult(null, null, [.. built.Errors.Select(i => i.Message)]);
    }

    private static DesignFileResult Refused(string problem) => new(null, null, [problem]);
}
