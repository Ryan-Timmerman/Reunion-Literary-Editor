using ReunionLiterary.Core.Search;

namespace ReunionLiterary.Data.Services;

/// <summary>What a search hit matched in.</summary>
public enum SearchHitKind
{
    /// <summary>The text of a document.</summary>
    Document,

    /// <summary>A node's name or description.</summary>
    Name,
}

/// <summary>A search (F-60): what to find, where, and how much to return.</summary>
/// <param name="UniverseId">Searches never cross universes.</param>
/// <param name="Text">What the person typed; see <see cref="SearchTerms"/> for how it is read.</param>
/// <param name="IncludeDocuments">Search the text of documents (the Documents tab).</param>
/// <param name="IncludeNames">Search names and descriptions (the Names and Descriptions tab).</param>
/// <param name="NodeTypeIds">
/// The scope checkboxes (F-60.1); null or empty means every type. A hit counts for its node's type, except a document in its owner's
/// documents panel (a series' planning document), which counts for the owner's type, so choosing "Series" finds the series' documents.
/// </param>
/// <param name="AllVersions">Also search older revisions and deleted items (F-60.5); the default is latest versions only.</param>
/// <param name="Take">The most hits to return in each list.</param>
public sealed record SearchRequest(
    Guid UniverseId,
    string Text,
    bool IncludeDocuments = true,
    bool IncludeNames = true,
    IReadOnlyCollection<Guid>? NodeTypeIds = null,
    bool AllVersions = false,
    int Take = SearchRequest.DefaultTake)
{
    public const int DefaultTake = 100;
}

/// <summary>One match. Opens the node (or, when it isn't the latest, that revision read-only: F-60.5).</summary>
/// <param name="Kind">Whether a document's text or a node's name or description matched.</param>
/// <param name="NodeId">The node the hit is on: the one to open.</param>
/// <param name="NodeTypeId">The node's type, for its badge and color.</param>
/// <param name="NodeName">What to call the node: for a document hit its name now, for a name hit the matched revision's name.</param>
/// <param name="RevisionId">The matched revision: a document revision or a node revision, depending on <paramref name="Kind"/>.</param>
/// <param name="Excerpt">The text around the match, split for highlighting (a document's text, or a node's description).</param>
/// <param name="ValidFrom">When the matched revision was saved: the date an older hit shows (F-60.5).</param>
/// <param name="IsLatest">Whether this is the node's current revision. False only when searching all versions.</param>
/// <param name="NodeIsDeleted">Whether the node is deleted now. True only when searching all versions.</param>
public sealed record SearchHit(
    SearchHitKind Kind,
    Guid NodeId,
    Guid NodeTypeId,
    Guid RevisionId,
    string NodeName,
    SearchExcerpt Excerpt,
    DateTime ValidFrom,
    bool IsLatest,
    bool NodeIsDeleted);

/// <summary>The answer to a <see cref="SearchRequest"/>.</summary>
/// <param name="Documents">Best first, at most <see cref="SearchRequest.Take"/>.</param>
/// <param name="Names">Best first, at most <see cref="SearchRequest.Take"/>.</param>
/// <param name="TotalDocuments">How many documents matched, up to <see cref="SearchService.MaxMatches"/>.</param>
/// <param name="TotalNames">How many names and descriptions matched, up to <see cref="SearchService.MaxMatches"/>.</param>
/// <param name="Words">The words that were searched for, which the page highlights.</param>
/// <param name="UnavailableReason">Set when search is off for this universe (an encrypted one, F-112.5); there are no hits then.</param>
public sealed record SearchResults(
    IReadOnlyList<SearchHit> Documents,
    IReadOnlyList<SearchHit> Names,
    int TotalDocuments,
    int TotalNames,
    IReadOnlyList<string> Words,
    string? UnavailableReason = null)
{
    public static SearchResults None(IReadOnlyList<string> words, string? unavailableReason = null) =>
        new([], [], 0, 0, words, unavailableReason);
}
