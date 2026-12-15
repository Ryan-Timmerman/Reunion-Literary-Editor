using System.Globalization;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Statistics;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Data.Services;

/// <summary>The rates statistics use (A.9): the universe's settings, or TRWEdit3's defaults.</summary>
public sealed record StatisticsAssumptions(int WordsPerPage, int WordsPerMinute, int TypicalBookLength)
{
    public const int DefaultTypicalBookLength = 100_000;
}

/// <summary>The statistics of a universe as it was at one time, with the rates they are shown at.</summary>
public sealed record UniverseStatisticsResult(UniverseStatistics Statistics, StatisticsAssumptions Assumptions, DateTime? At);

/// <summary>One element's statistics (F-18.1).</summary>
public sealed record ElementStatisticsResult(StatisticsNode Node, StatisticsAssumptions Assumptions, DateTime? At);

/// <summary>
/// Per-element and universe statistics (F-18.1, F-80). It reads the live nodes and the stored word counts at a time (F-108) and
/// hands them to <see cref="StatisticsCalculator"/>; nothing is counted here (R-13). Viewers may read them, as they may read the
/// nodes and documents the numbers come from.
/// </summary>
public sealed class StatisticsService(
    DataServiceDependencies deps, SnapshotService snapshots, DocumentService documents, UniverseService universes, SettingsService settings)
    : DataServiceBase(deps)
{
    /// <summary>The universe's statistics at <paramref name="at"/> (null for now).</summary>
    public async Task<UniverseStatisticsResult> GetUniverseAsync(Guid universeId, DateTime? at = null, CancellationToken ct = default)
    {
        var input = await ReadAsync(universeId, at, ct).ConfigureAwait(false);
        return new UniverseStatisticsResult(StatisticsCalculator.Universe(input.Types, input.Rules, input.Items), input.Assumptions, at);
    }

    /// <summary>The statistics of one element and everything below it at <paramref name="at"/>; <see cref="DataErrorCode.NotFound"/> if it isn't there then, or holds a document itself.</summary>
    public async Task<ElementStatisticsResult> GetElementAsync(Guid universeId, Guid nodeId, DateTime? at = null, CancellationToken ct = default)
    {
        var input = await ReadAsync(universeId, at, ct).ConfigureAwait(false);
        var node = StatisticsCalculator.Element(nodeId, input.Types, input.Rules, input.Items)
            ?? throw NotFound("element", nodeId);
        return new ElementStatisticsResult(node, input.Assumptions, at);
    }

    /// <summary>The rates in force at <paramref name="at"/> (A.9), falling back to the defaults for a missing or unreadable value.</summary>
    public async Task<StatisticsAssumptions> GetAssumptionsAsync(Guid universeId, DateTime? at = null, CancellationToken ct = default) =>
        AssumptionsFrom(await settings.GetSettingsAsync(universeId, at, ct).ConfigureAwait(false));

    internal static StatisticsAssumptions AssumptionsFrom(IReadOnlyDictionary<string, string> values) => new(
        Positive(values, UniverseSettingKeys.WordsPerPage, DocumentMetrics.DefaultWordsPerPage),
        Positive(values, UniverseSettingKeys.WordsPerMinute, DocumentMetrics.DefaultWordsPerMinute),
        Positive(values, UniverseSettingKeys.TypicalBookLength, StatisticsAssumptions.DefaultTypicalBookLength));

    private static int Positive(IReadOnlyDictionary<string, string> values, string key, int fallback) =>
        values.TryGetValue(key, out var text) && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : fallback;

    private async Task<Input> ReadAsync(Guid universeId, DateTime? at, CancellationToken ct)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var structure = await universes.GetStructureRowsAsync(universeId, ct).ConfigureAwait(false);
        var nodes = await snapshots.GetUniverseNodesAsync(universeId, at, ct).ConfigureAwait(false);
        var words = await documents.GetWordCountsAsync(universeId, at, ct).ConfigureAwait(false);
        var values = await settings.GetSettingsAsync(universeId, at, ct).ConfigureAwait(false);

        var types = structure.NodeTypes
            .Select(t => new StatisticsType(
                t.Id, t.Name, t.PluralName, t.HasDocument, t.ManuscriptRole, t.SystemKey == UniverseStructure.UniverseSystemKey, t.ColorHex))
            .ToList();
        var rules = structure.ChildRules.Select(r => (r.ParentNodeTypeId, r.ChildNodeTypeId)).ToList();

        // Nodes come in sibling order, which the statistics keep.
        var items = nodes.Select(n => new StatisticsItem(n.NodeId, n.ParentNodeId, n.Name, n.NodeTypeId, words.GetValueOrDefault(n.NodeId))).ToList();
        return new Input(types, rules, items, AssumptionsFrom(values));
    }

    private sealed record Input(
        IReadOnlyList<StatisticsType> Types, IReadOnlyList<(Guid Parent, Guid Child)> Rules, IReadOnlyList<StatisticsItem> Items, StatisticsAssumptions Assumptions);
}
