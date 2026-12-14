using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Importer.Legacy;

namespace ReunionLiterary.Importer;

/// <summary>
/// Imports a TRWEdit3 file (W-07, Appendix B) into a new universe owned by the current user, then reads
/// it back through the services to check it (W-07.7): live nodes per type, and every document revision's
/// word count against the legacy HTML's.
/// </summary>
public sealed class Trw3Importer(
    ImportService imports, UniverseService universes, SnapshotService snapshots, DocumentService documents, TimeProvider clock)
{
    /// <summary>
    /// Whether <paramref name="path"/> lacks a plain SQLite header, so it needs a password (W-07.4): lets
    /// the app ask for one before importing. A file that isn't a database at all also answers true.
    /// </summary>
    public static bool NeedsPassword(string path) => LegacyFile.NeedsPassword(path);

    /// <summary>Imports <paramref name="path"/> (<c>.trw3</c> or <c>.trwedit</c>, W-07.2), named after the file unless <paramref name="universeName"/> is given.</summary>
    /// <exception cref="ImportException">The file can't be read (missing, wrong password, unknown version).</exception>
    /// <exception cref="Data.DataException">The mapped history broke a data rule; nothing was written.</exception>
    public async Task<ImportReport> ImportAsync(string path, string? password = null, string? universeName = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        LegacyUniverse legacy;
        using (var file = LegacyFile.Open(path, password))
        {
            legacy = file.Read();
        }

        var name = string.IsNullOrWhiteSpace(universeName) ? Path.GetFileNameWithoutExtension(path) : universeName.Trim();
        var mapping = LegacyMapper.Map(legacy, name, clock);
        var result = await imports.ImportAsync(mapping.Import, ct).ConfigureAwait(false);
        return await ReportAsync(Path.GetFullPath(path), legacy, mapping, result, ct).ConfigureAwait(false);
    }

    private async Task<ImportReport> ReportAsync(string path, LegacyUniverse legacy, LegacyMapping mapping, ImportResult result, CancellationToken ct)
    {
        var import = mapping.Import;
        var structure = await universes.GetStructureRowsAsync(result.Universe.Id, ct).ConfigureAwait(false);
        var final = import.Nodes.ToDictionary(n => n.Key, n => n.Revisions[^1], StringComparer.Ordinal);

        // Live nodes per type: mapped vs. read back.
        var typeKeyById = structure.NodeTypes.ToDictionary(t => t.Id, t => t.SystemKey ?? t.Key);
        var readBack = (await snapshots.GetUniverseNodesAsync(result.Universe.Id, ct: ct).ConfigureAwait(false))
            .Where(n => n.NodeId != result.Universe.RootNodeId)
            .GroupBy(n => typeKeyById[n.NodeTypeId])
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var nodeTypes = new List<NodeTypeCount>();
        var verificationErrors = new List<string>();
        // In the template's order (Text Library, Reference Topics, Scratchpad, documents), without the root.
        var order = import.Structure.NodeTypes.Select(t => t.Key).ToList();
        foreach (var type in structure.NodeTypes.Where(t => t.SystemKey != Core.Structures.UniverseStructure.UniverseSystemKey).OrderBy(t => order.IndexOf(t.Key)))
        {
            var key = type.SystemKey ?? type.Key;
            var nodes = import.Nodes.Where(n => n.TypeSystemKey == key).ToList();
            var live = nodes.Count(n => !n.Revisions[^1].IsDeleted);
            nodeTypes.Add(new NodeTypeCount(key, type.PluralName, nodes.Count, live, nodes.Count - live, nodes.Sum(n => n.Revisions.Count)));
            var actual = readBack.GetValueOrDefault(key);
            if (actual != live)
            {
                verificationErrors.Add($"{type.PluralName}: {live} mapped live, {actual} read back");
            }
        }

        // Word counts: every revision, legacy HTML vs. stored; current documents vs. TRWEdit3's statistics.
        var mismatches = new List<WordCountMismatch>();
        var differences = new List<LegacyCountDifference>();
        int checkedRevisions = 0, storyBefore = 0, storyAfter = 0, storyLegacy = 0, allBefore = 0, allAfter = 0, allLegacy = 0;
        foreach (var (key, document) in mapping.Documents.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            var history = await documents.GetHistoryAsync(result.NodeIds[key], ct).ConfigureAwait(false);
            IReadOnlyList<string> raw = document.RawHtml.Count > 0 ? document.RawHtml : [""];
            if (history.Count != raw.Count)
            {
                verificationErrors.Add($"{key}: {raw.Count} document revisions mapped, {history.Count} read back");
                continue;
            }

            for (var i = 0; i < raw.Count; i++)
            {
                var before = WordCounter.CountHtml(raw[i]);
                if (before != history[i].WordCount)
                {
                    mismatches.Add(new WordCountMismatch(key, document.DocumentsId, i, before, history[i].WordCount));
                }

                checkedRevisions++;
            }

            if (final[key].IsDeleted)
            {
                continue;
            }

            var currentBefore = WordCounter.CountHtml(raw[^1]);
            var currentAfter = history[^1].WordCount;
            var currentLegacy = LegacyWordCounter.Count(raw[^1]);
            allBefore += currentBefore;
            allAfter += currentAfter;
            allLegacy += currentLegacy;
            if (document.TypeSystemKey == "storyText")
            {
                storyBefore += currentBefore;
                storyAfter += currentAfter;
                storyLegacy += currentLegacy;
            }

            var difference = currentAfter - currentLegacy;
            if (Math.Abs(difference) >= ImportReport.LegacyToleranceMinimumWords
                && Math.Abs(difference) > ImportReport.LegacyTolerance * currentLegacy)
            {
                var percent = currentLegacy == 0 ? 100.0 : 100.0 * difference / currentLegacy;
                differences.Add(new LegacyCountDifference(key, document.DocumentsId, currentAfter, currentLegacy, percent));
            }
        }

        var references = structure.ReferenceTypes.Select(t => new ReferenceCount(
            t.SystemKey ?? t.Key,
            t.Name,
            import.References.Count(r => r.ReferenceTypeSystemKey == t.SystemKey),
            import.References.Count(r => r.ReferenceTypeSystemKey == t.SystemKey && r.ValidTo is null))).ToList();

        return new ImportReport
        {
            SourceFile = path,
            SchemaVersion = legacy.SchemaVersion,
            IsEncrypted = legacy.IsEncrypted,
            IsProtected = import.Structure.Settings.GetValueOrDefault(Core.Structures.UniverseSettingKeys.IsProtected) == "true",
            UniverseId = result.Universe.Id,
            UniverseName = result.Universe.Name,
            CreatedAt = result.Universe.CreatedAt,
            NodeIds = result.NodeIds,
            NodeTypes = nodeTypes,
            DocumentRevisions = import.Nodes.Sum(n => n.Documents.Count),
            Labels = import.Nodes.Sum(n => n.Documents.Sum(d => d.Labels.Count(l => l.Text is not null))),
            References = references,
            TimesAdjusted = mapping.TimesAdjusted,
            AutoSavesSkipped = legacy.AutoSaveCount,
            Warnings = mapping.Warnings,
            RevisionsChecked = checkedRevisions,
            Mismatches = mismatches,
            LegacyDifferences = differences,
            StoryWords = new WordTotals(storyBefore, storyAfter, storyLegacy),
            AllWords = new WordTotals(allBefore, allAfter, allLegacy),
            VerificationErrors = verificationErrors,
        };
    }
}

public static class ImporterServiceCollectionExtensions
{
    /// <summary>Adds <see cref="Trw3Importer"/>. The host also registers the data services and its <see cref="IHtmlCleaner"/>.</summary>
    public static IServiceCollection AddReunionImporter(this IServiceCollection services)
    {
        services.TryAddScoped<Trw3Importer>();
        return services;
    }
}
