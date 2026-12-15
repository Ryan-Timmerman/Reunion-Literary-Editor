using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Search;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// Global search (F-60, A.8): full-text search over document text and over names and descriptions, in one universe. The database
/// finds and ranks the matching revisions and returns their IDs; this service loads them through the services' usual path (so
/// content is read through <c>IContentProtector</c>, A.13), decides which count as "latest", and cuts the excerpts in C#.
/// </summary>
public sealed class SearchService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>
    /// The most matches kept in each list. A word that is in almost every document would otherwise load them all; the best
    /// <see cref="MaxMatches"/> by rank are kept, and the page says the list was cut.
    /// </summary>
    public const int MaxMatches = 2000;

    /// <summary>How many ranked matches one database read returns (see <see cref="CollectAsync{T}"/>).</summary>
    private const int PageSize = 2000;

    /// <summary>The most matches read from the database for one list, however many of them qualify.</summary>
    private const int MaxScanned = 20_000;

    /// <summary>Searches one universe (F-60). Needs at least the Viewer role; on the server, row-level security applies as well (A.11).</summary>
    public async Task<SearchResults> SearchAsync(SearchRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureAsync(request.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);

        var terms = SearchTerms.Parse(request.Text);
        var capability = await Deps.Capabilities.CheckAsync(request.UniverseId, UniverseCapability.FullTextSearch, ct).ConfigureAwait(false);
        if (!capability.IsAllowed)
        {
            return SearchResults.None(terms.Words, capability.Reason ?? "Search isn't available for this universe.");
        }

        if (terms.IsEmpty)
        {
            return SearchResults.None(terms.Words);
        }

        var take = Math.Clamp(request.Take, 1, 500);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var types = request.NodeTypeIds is { Count: > 0 } ids ? await TypeScope.LoadAsync(db, request.UniverseId, ids, ct).ConfigureAwait(false) : null;

        var (documents, totalDocuments) = request.IncludeDocuments
            ? await FindDocumentsAsync(db, request, terms, types, take, ct).ConfigureAwait(false)
            : ([], 0);
        var (names, totalNames) = request.IncludeNames
            ? await FindNamesAsync(db, request, terms, types, take, ct).ConfigureAwait(false)
            : ([], 0);
        return new SearchResults(documents, names, totalDocuments, totalNames, terms.Words);
    }

    private async Task<(IReadOnlyList<SearchHit> Hits, int Total)> FindDocumentsAsync(
        ReunionDbContext db, SearchRequest request, SearchTerms terms, TypeScope? types, int take, CancellationToken ct)
    {
        var (matches, more) = await CollectAsync(
            offset => db.FindDocumentRevisionsAsync(request.UniverseId, terms, currentOnly: !request.AllVersions, PageSize, offset, ct),
            async ranked =>
            {
                var rank = Ranks(ranked);

                // Everything but the text, which is only loaded for the page that is shown.
                var rows = await IdChunks.LoadAsync(ranked, chunk => (
                    from r in db.DocumentRevisions.AsNoTracking()
                    where chunk.Contains(r.Id)
                    join n in db.Nodes on r.NodeId equals n.Id
                    join c in db.NodeRevisions.Where(x => x.ValidTo == null) on r.NodeId equals c.NodeId
                    join p in db.Nodes on c.ParentNodeId equals (Guid?)p.Id into parents
                    from p in parents.DefaultIfEmpty()
                    select new DocumentRow(r.Id, r.NodeId, n.NodeTypeId, (Guid?)p.NodeTypeId, r.ValidFrom, r.ValidTo, c.IsDeleted)).ToListAsync(ct)).ConfigureAwait(false);

                return rows
                    .Where(r => (types is null || types.Allows(r.NodeTypeId, r.ParentTypeId)) && (request.AllVersions || (r.ValidTo is null && !r.IsDeleted)))
                    .OrderBy(r => rank[r.Id])
                    .ToList();
            }).ConfigureAwait(false);
        var page = matches.Take(take).ToList();

        var texts = (await IdChunks.LoadAsync(page.Select(r => r.Id), chunk =>
                db.DocumentRevisions.AsNoTracking().Where(r => chunk.Contains(r.Id)).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.Id, r => Unprotect(r.UniverseId, r.PlainText));
        var names = await CurrentNamesAsync(db, page.Select(r => r.NodeId), ct).ConfigureAwait(false);

        var hits = page.Select(r => new SearchHit(
            SearchHitKind.Document, r.NodeId, r.NodeTypeId, r.Id, names[r.NodeId],
            SearchExcerpt.Build(texts[r.Id], terms.Words), r.ValidFrom, IsLatest: r.ValidTo is null, NodeIsDeleted: r.IsDeleted)).ToList();
        return (hits, Total(matches.Count, more));
    }

    private async Task<(IReadOnlyList<SearchHit> Hits, int Total)> FindNamesAsync(
        ReunionDbContext db, SearchRequest request, SearchTerms terms, TypeScope? types, int take, CancellationToken ct)
    {
        // Only a revision that changed the text is indexed, so a name's matches include old revisions the latest-only search then drops.
        // Reading on page by page (CollectAsync) means a handful of live matches are still found among thousands of old ones.
        var (candidates, more) = await CollectAsync(
            offset => db.FindNodeRevisionsAsync(request.UniverseId, terms, PageSize, offset, ct),
            async ranked =>
            {
                var rank = Ranks(ranked);

                // The matched revision and the node's current one: "latest" means the text is still the node's text.
                // Compared after unprotecting, because ciphertext would differ even for equal text.
                var rows = await IdChunks.LoadAsync(ranked, chunk => (
                    from r in db.NodeRevisions.AsNoTracking()
                    where chunk.Contains(r.Id)
                    join n in db.Nodes on r.NodeId equals n.Id
                    join c in db.NodeRevisions.AsNoTracking().Where(x => x.ValidTo == null) on r.NodeId equals c.NodeId
                    join p in db.Nodes on c.ParentNodeId equals (Guid?)p.Id
                    where c.ParentNodeId != null // the universe's own name isn't a search result
                    select new { Matched = r, Current = c, n.NodeTypeId, ParentTypeId = p.NodeTypeId }).ToListAsync(ct)).ConfigureAwait(false);

                return rows
                    .Where(x => types is null || types.Allows(x.NodeTypeId, x.ParentTypeId))
                    .Select(x => new NameCandidate(
                        x.Matched,
                        x.NodeTypeId,
                        x.Current.IsDeleted,
                        Unprotect(x.Matched.UniverseId, x.Matched.Name),
                        Unprotect(x.Matched.UniverseId, x.Matched.Description),
                        x.Current.Id == x.Matched.Id
                            || (Unprotect(x.Current.UniverseId, x.Current.Name) == Unprotect(x.Matched.UniverseId, x.Matched.Name)
                                && Unprotect(x.Current.UniverseId, x.Current.Description) == Unprotect(x.Matched.UniverseId, x.Matched.Description))))
                    .OrderBy(x => rank[x.Matched.Id])
                    .ToList();
            }).ConfigureAwait(false);

        // Latest only: the best revision of each live node whose text is still current. All versions: every matching revision.
        var matches = request.AllVersions
            ? candidates
            : [.. candidates.Where(x => x.IsLatest && !x.NodeIsDeleted).DistinctBy(x => x.Matched.NodeId)];

        var hits = matches.Take(take).Select(x => new SearchHit(
            SearchHitKind.Name, x.Matched.NodeId, x.NodeTypeId, x.Matched.Id, x.Name,
            SearchExcerpt.Build(x.Description, terms.Words), x.Matched.ValidFrom, x.IsLatest, x.NodeIsDeleted)).ToList();
        return (hits, Total(matches.Count, more));
    }

    /// <summary>
    /// Reads ranked matches from the database a page at a time and keeps the ones <paramref name="qualify"/> lets through (the type scope,
    /// live nodes, latest text: structure the database can't judge from its index), until there are <see cref="MaxMatches"/> of them, the
    /// matches run out, or <see cref="MaxScanned"/> have been read. Reading on is what stops a common word's thousands of old revisions from
    /// hiding the few live ones.
    /// </summary>
    /// <returns>The qualifying matches best first, and whether reading stopped before the matches ran out (there may be more).</returns>
    private static async Task<(List<T> Matches, bool More)> CollectAsync<T>(
        Func<int, Task<List<Guid>>> page, Func<List<Guid>, Task<List<T>>> qualify)
    {
        var matches = new List<T>();
        for (var offset = 0; offset < MaxScanned; offset += PageSize)
        {
            var ranked = await page(offset).ConfigureAwait(false);
            matches.AddRange(await qualify(ranked).ConfigureAwait(false));
            if (ranked.Count < PageSize)
            {
                return (matches, false);
            }

            if (matches.Count >= MaxMatches)
            {
                return (matches, true);
            }
        }

        return (matches, true);
    }

    /// <summary>The count of a list: when reading stopped early it is at least <see cref="MaxMatches"/>, which is what tells the page the list was cut.</summary>
    private static int Total(int found, bool more) => more ? Math.Max(found, MaxMatches) : found;

    private sealed record DocumentRow(Guid Id, Guid NodeId, Guid NodeTypeId, Guid? ParentTypeId, DateTime ValidFrom, DateTime? ValidTo, bool IsDeleted);

    private sealed record NameCandidate(NodeRevision Matched, Guid NodeTypeId, bool NodeIsDeleted, string Name, string Description, bool IsLatest);

    /// <summary>Each node's current name, for naming a document's hit.</summary>
    private async Task<Dictionary<Guid, string>> CurrentNamesAsync(ReunionDbContext db, IEnumerable<Guid> nodeIds, CancellationToken ct)
    {
        var revisions = await IdChunks.LoadAsync(nodeIds.Distinct(), chunk =>
            db.NodeRevisions.AsNoTracking().Current().Where(r => chunk.Contains(r.NodeId)).ToListAsync(ct)).ConfigureAwait(false);
        return revisions.ToDictionary(r => r.NodeId, r => Unprotect(r.UniverseId, r.Name));
    }

    /// <summary>
    /// The scope checkboxes (F-60.1) as a rule. A hit counts for its own node type, except a document listed in its owner's documents
    /// panel (a Series' planning document), which counts for the owner's type, so "Series" finds the series' documents. It is the
    /// structure that says which documents those are (<see cref="ChildDisplay.DocumentsPanel"/>), never a type's name.
    /// </summary>
    private sealed class TypeScope(HashSet<Guid> types, HashSet<(Guid Parent, Guid Child)> panelDocuments)
    {
        public static async Task<TypeScope> LoadAsync(ReunionDbContext db, Guid universeId, IReadOnlyCollection<Guid> types, CancellationToken ct)
        {
            var rules = await db.NodeTypeChildRules.AsNoTracking()
                .Where(r => r.UniverseId == universeId && r.ChildDisplay == ChildDisplay.DocumentsPanel)
                .Select(r => new { r.ParentNodeTypeId, r.ChildNodeTypeId }).ToListAsync(ct).ConfigureAwait(false);
            return new TypeScope([.. types], [.. rules.Select(r => (r.ParentNodeTypeId, r.ChildNodeTypeId))]);
        }

        public bool Allows(Guid nodeTypeId, Guid? parentTypeId) =>
            types.Contains(parentTypeId is { } parent && panelDocuments.Contains((parent, nodeTypeId)) ? parent : nodeTypeId);
    }

    private static Dictionary<Guid, int> Ranks(List<Guid> ranked)
    {
        var rank = new Dictionary<Guid, int>(ranked.Count);
        for (var i = 0; i < ranked.Count; i++)
        {
            rank.TryAdd(ranked[i], i);
        }

        return rank;
    }
}
