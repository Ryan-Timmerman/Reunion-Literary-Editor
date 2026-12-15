using ReunionLiterary.Core.Search;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The search page's state (F-60.1) and how it travels: the URL carries all of it (F-103), so a search can be bookmarked, opened in
/// its own tab, and survive a refresh. Only what differs from the defaults is written, so a plain search reads
/// <c>universe/{id}/search?q=dragon</c>. Plain C#, so the page only draws it.
/// </summary>
public sealed class SearchForm
{
    /// <summary>What was typed.</summary>
    public string Text { get; set; } = "";

    /// <summary>The Documents list (on by default).</summary>
    public bool IncludeDocuments { get; set; } = true;

    /// <summary>The Names and Descriptions list (on by default).</summary>
    public bool IncludeNames { get; set; } = true;

    /// <summary>Older versions and deleted items too (F-60.5); off by default.</summary>
    public bool AllVersions { get; set; }

    /// <summary>The keys of the node types the search is limited to; empty means everywhere. Keys, not IDs, so a link reads well and survives a restore.</summary>
    public HashSet<string> TypeKeys { get; } = new(StringComparer.Ordinal);

    /// <summary>Whether anything limits the search to part of the universe.</summary>
    public bool IsScoped => TypeKeys.Count > 0;

    /// <summary>The form a URL describes. A missing flag is its default; anything unreadable is ignored.</summary>
    public static SearchForm FromQuery(string? text, string? scope, bool? allVersions, bool? documents, bool? names)
    {
        var form = new SearchForm
        {
            Text = text ?? "",
            AllVersions = allVersions ?? false,
            IncludeDocuments = documents ?? true,
            IncludeNames = names ?? true,
        };
        foreach (var key in (scope ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            form.TypeKeys.Add(key);
        }

        return form;
    }

    /// <summary>The page's address for this form in a universe (relative to the app).</summary>
    public string ToUrl(Guid universeId)
    {
        var parts = new List<string>();
        if (Text.Length > 0)
        {
            parts.Add("q=" + Uri.EscapeDataString(Text));
        }

        if (TypeKeys.Count > 0)
        {
            parts.Add("scope=" + string.Join(',', TypeKeys.Order(StringComparer.Ordinal).Select(Uri.EscapeDataString)));
        }

        if (AllVersions)
        {
            parts.Add("all=true");
        }

        if (!IncludeDocuments)
        {
            parts.Add("docs=false");
        }

        if (!IncludeNames)
        {
            parts.Add("names=false");
        }

        return $"universe/{universeId:D}/search" + (parts.Count == 0 ? "" : "?" + string.Join('&', parts));
    }

    /// <summary>
    /// The search to run, or null when there is nothing to ask: no words, or neither list wanted. A key that names no type of this
    /// universe (an old link, a type since removed) is dropped; if that leaves the scope empty the search runs everywhere, which is
    /// what the page then shows (<see cref="UnknownScopeKeys"/> says so).
    /// </summary>
    public SearchRequest? ToRequest(UniverseModel model, int take = SearchRequest.DefaultTake)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (SearchTerms.Parse(Text).IsEmpty || (!IncludeDocuments && !IncludeNames))
        {
            return null;
        }

        var types = model.Structure.NodeTypes.Where(t => TypeKeys.Contains(t.Key)).Select(t => t.Id).ToList();
        return new SearchRequest(model.Universe.Id, Text, IncludeDocuments, IncludeNames, types.Count > 0 ? types : null, AllVersions, take);
    }

    /// <summary>The scope keys that name no node type of this universe.</summary>
    public IReadOnlyList<string> UnknownScopeKeys(UniverseModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var known = model.Structure.NodeTypes.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        return [.. TypeKeys.Where(k => !known.Contains(k)).Order(StringComparer.Ordinal)];
    }

    /// <summary>Checks or unchecks one type.</summary>
    public void SetType(string typeKey, bool selected)
    {
        if (selected)
        {
            TypeKeys.Add(typeKey);
        }
        else
        {
            TypeKeys.Remove(typeKey);
        }
    }
}
