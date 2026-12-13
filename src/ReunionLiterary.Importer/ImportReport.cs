using System.Globalization;
using System.Text;

namespace ReunionLiterary.Importer;

/// <summary>
/// The import report (W-07.7): what was imported, what was skipped or changed, and the checks that make
/// the import useful as a test (Milestone 1). Holds counts, keys and legacy IDs, never content.
/// </summary>
public sealed class ImportReport
{
    /// <summary>A document whose current count differs from TRWEdit3's statistics count by more than this is flagged.</summary>
    public const double LegacyTolerance = 0.05;

    /// <summary>Differences of fewer words than this are never flagged, so tiny documents don't flood the list.</summary>
    public const int LegacyToleranceMinimumWords = 3;

    public required string SourceFile { get; init; }
    public required string SchemaVersion { get; init; }
    public required bool IsEncrypted { get; init; }
    public required bool IsProtected { get; init; }
    public required Guid UniverseId { get; init; }
    public required string UniverseName { get; init; }
    public required DateTime CreatedAt { get; init; }

    /// <summary>The node each legacy key became (e.g. <c>scenes:12</c>, <c>documents:40</c>); not printed.</summary>
    public required IReadOnlyDictionary<string, Guid> NodeIds { get; init; }

    public required IReadOnlyList<NodeTypeCount> NodeTypes { get; init; }
    public required int DocumentRevisions { get; init; }
    public required int Labels { get; init; }
    public required IReadOnlyList<ReferenceCount> References { get; init; }
    public required int TimesAdjusted { get; init; }
    public required int AutoSavesSkipped { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Document revisions whose word count was checked: legacy HTML vs. stored (cleaned) HTML.</summary>
    public required int RevisionsChecked { get; init; }

    /// <summary>Revisions whose stored count differs from the legacy HTML's count with the same counter. Must be empty.</summary>
    public required IReadOnlyList<WordCountMismatch> Mismatches { get; init; }

    /// <summary>Current documents whose count differs from TRWEdit3's statistics count beyond the tolerance (information only).</summary>
    public required IReadOnlyList<LegacyCountDifference> LegacyDifferences { get; init; }

    /// <summary>Live story text (live scenes' current Story Text), and all live current documents.</summary>
    public required WordTotals StoryWords { get; init; }

    public required WordTotals AllWords { get; init; }

    /// <summary>Node types whose live count read back from the database differs from the mapped count. Must be empty.</summary>
    public required IReadOnlyList<string> VerificationErrors { get; init; }

    public bool Passed => Mismatches.Count == 0 && VerificationErrors.Count == 0;

    public string ToText()
    {
        var c = CultureInfo.InvariantCulture;
        var text = new StringBuilder();
        void Line(FormattableString s) => text.AppendLine(s.ToString(c));

        Line($"# Import report: {UniverseName}");
        Line($"");
        Line($"- Source: {SourceFile} (schema {SchemaVersion}{(IsEncrypted ? ", encrypted" : "")})");
        Line($"- Universe: {UniverseId}, created {CreatedAt:yyyy-MM-dd HH:mm:ss} UTC{(IsProtected ? ", protected" : "")}");
        Line($"- Result: {(Passed ? "PASSED" : "FAILED")}");
        Line($"");
        Line($"## Nodes");
        Line($"");
        Line($"| Type | Nodes | Live | Deleted | Revisions |");
        Line($"|---|---:|---:|---:|---:|");
        foreach (var t in NodeTypes)
        {
            Line($"| {t.Name} | {t.Nodes} | {t.Live} | {t.Deleted} | {t.Revisions} |");
        }

        Line($"");
        Line($"- Document revisions: {DocumentRevisions}; version labels: {Labels}");
        foreach (var r in References)
        {
            Line($"- {r.Name} links: {r.Lifetimes} lifetimes, {r.Live} live");
        }

        Line($"- Times moved to keep history consistent: {TimesAdjusted}");
        Line($"- Autosaves not imported (Q-04): {AutoSavesSkipped}");
        Line($"");
        Line($"## Word counts");
        Line($"");
        Line($"| | Legacy HTML | Stored | TRWEdit3 statistics |");
        Line($"|---|---:|---:|---:|");
        Line($"| Story text (live) | {StoryWords.Before} | {StoryWords.After} | {StoryWords.Legacy} |");
        Line($"| All live documents | {AllWords.Before} | {AllWords.After} | {AllWords.Legacy} |");
        Line($"");
        Line($"- Revisions checked (legacy HTML vs. stored, same counter): {RevisionsChecked}; mismatches: {Mismatches.Count}");
        foreach (var m in Mismatches)
        {
            Line($"  - {m.Key} revision {m.RevisionIndex + 1}: {m.Before} → {m.After}");
        }

        Line($"- Live documents differing from TRWEdit3's statistics count by more than {LegacyTolerance * 100:0}% (and {LegacyToleranceMinimumWords}+ words; information only): {LegacyDifferences.Count}");
        foreach (var d in LegacyDifferences)
        {
            Line($"  - {d.Key}: {d.Stored} vs. {d.Legacy} ({d.Percent:+0.0;-0.0}%)");
        }

        Line($"");
        Line($"## Verification");
        Line($"");
        Line($"- Live nodes read back per type: {(VerificationErrors.Count == 0 ? "all match" : "MISMATCH")}");
        foreach (var e in VerificationErrors)
        {
            Line($"  - {e}");
        }

        Line($"");
        Line($"## Warnings ({Warnings.Count})");
        Line($"");
        foreach (var w in Warnings)
        {
            Line($"- {w}");
        }

        return text.ToString();
    }
}

public sealed record NodeTypeCount(string SystemKey, string Name, int Nodes, int Live, int Deleted, int Revisions);

public sealed record ReferenceCount(string SystemKey, string Name, int Lifetimes, int Live);

public sealed record WordCountMismatch(string Key, long DocumentsId, int RevisionIndex, int Before, int After);

public sealed record LegacyCountDifference(string Key, long DocumentsId, int Stored, int Legacy, double Percent);

/// <summary>Words counted on the legacy HTML (<c>Before</c>), stored after cleaning (<c>After</c>), and by TRWEdit3's statistics (<c>Legacy</c>).</summary>
public sealed record WordTotals(int Before, int After, int Legacy);
