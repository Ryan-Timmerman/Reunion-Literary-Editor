using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>How the library's documents are ordered.</summary>
public enum LibrarySort
{
    /// <summary>The most recently saved first.</summary>
    Recent,

    /// <summary>By name.</summary>
    Name,
}

/// <summary>
/// The historical library's state (F-92) and how it travels: the address carries the filter, the sort, the selected document and the
/// selected revision (F-103), so a place in the library can be bookmarked and survives a refresh. Only what differs from the
/// defaults is written.
/// </summary>
/// <param name="Text">Part of a name to look for (empty: everything).</param>
/// <param name="OnlyDeleted">Only documents whose item is deleted.</param>
/// <param name="Sort">The order of the list.</param>
/// <param name="NodeId">The selected document.</param>
/// <param name="RevisionId">The selected revision of it.</param>
public sealed record LibraryForm(string Text, bool OnlyDeleted, LibrarySort Sort, Guid? NodeId, Guid? RevisionId)
{
    /// <summary>The form a URL describes; anything unreadable is ignored.</summary>
    public static LibraryForm FromQuery(string? text, bool? deleted, string? sort, Guid? node, Guid? revision) => new(
        text?.Trim() ?? "",
        deleted ?? false,
        string.Equals(sort, "name", StringComparison.Ordinal) ? LibrarySort.Name : LibrarySort.Recent,
        node,
        node is null ? null : revision);

    /// <summary>The page's address for this form in a universe (relative to the app).</summary>
    public string ToUrl(Guid universeId)
    {
        var parts = new List<string>();
        if (Text.Length > 0)
        {
            parts.Add("q=" + Uri.EscapeDataString(Text));
        }

        if (OnlyDeleted)
        {
            parts.Add("deleted=true");
        }

        if (Sort == LibrarySort.Name)
        {
            parts.Add("sort=name");
        }

        if (NodeId is { } node)
        {
            parts.Add($"node={node:D}");
            if (RevisionId is { } revision)
            {
                parts.Add($"revision={revision:D}");
            }
        }

        return $"universe/{universeId:D}/library" + (parts.Count == 0 ? "" : "?" + string.Join('&', parts));
    }

    /// <summary>The same form with another document selected (and none of its revisions yet).</summary>
    public LibraryForm WithDocument(Guid? nodeId) => this with { NodeId = nodeId, RevisionId = null };

    /// <summary>The same form with a revision of the selected document selected.</summary>
    public LibraryForm WithRevision(Guid? revisionId) => this with { RevisionId = revisionId };
}

/// <summary>
/// The historical library (F-92) as the page draws it: every document of the universe, deleted or not, filtered and ordered, each with what the
/// list shows (type badge, name, owner, [DELETED], where it was), decided in C#. The revisions of one document are
/// <see cref="Revisions"/>, with the name the document had when each was saved.
/// </summary>
public sealed class DocumentLibraryModel(UniverseModel model, IReadOnlyList<LibraryDocument> documents)
{
    /// <summary>How many documents the list shows before "Show more" (the library lists every document ever, F-92 "paginate").</summary>
    public const int PageSize = 100;

    /// <summary>Every document in the library.</summary>
    public int Total => documents.Count;

    /// <summary>How many of them are deleted now.</summary>
    public int Deleted => documents.Count(d => d.IsDeleted);

    /// <summary>The document with this node, or null.</summary>
    public LibraryDocument? Find(Guid nodeId) => documents.FirstOrDefault(d => d.NodeId == nodeId);

    /// <summary>The documents the form selects: the name contains the text (ignoring case), deleted ones only if asked, in the chosen order.</summary>
    public IReadOnlyList<LibraryRow> Rows(LibraryForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var found = documents
            .Where(d => !form.OnlyDeleted || d.IsDeleted)
            .Where(d => form.Text.Length == 0
                || d.Name.Contains(form.Text, StringComparison.CurrentCultureIgnoreCase)
                || (d.Owner?.Name.Contains(form.Text, StringComparison.CurrentCultureIgnoreCase) ?? false));
        var ordered = form.Sort == LibrarySort.Name
            ? found.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.NodeId)
            : found.OrderByDescending(d => d.LastSaved).ThenBy(d => d.NodeId);
        return [.. ordered.Select(Row)];
    }

    /// <summary>One list row: the document with its type's name, its owner as a sentence, and where it is or was.</summary>
    public LibraryRow Row(LibraryDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var type = model.Type(document.NodeTypeId);
        var live = !document.IsDeleted && model.Node(document.NodeId) is not null;
        return new LibraryRow(
            document,
            type.Name,
            OwnerText(model, document.Owner),
            live ? model.SearchPath(document.NodeId) : model.WhereDeletedFrom(document.NodeTypeId, document.Owner?.NodeId));
    }

    /// <summary>"Scene “Opening”", with "(deleted)" if that is gone too; null for a document without an owner.</summary>
    public static string? OwnerText(UniverseModel model, LibraryOwner? owner)
    {
        ArgumentNullException.ThrowIfNull(model);
        return owner is null ? null : $"{model.Type(owner.NodeTypeId).Name} “{owner.Name}”{(owner.IsDeleted ? " (deleted)" : "")}";
    }

    /// <summary>
    /// A document's revisions, newest first, each with the name the document had when it was saved (F-92.1 "by edit time and name"):
    /// the name of the last metadata revision that began at or before the save, else the earliest name known.
    /// </summary>
    public static IReadOnlyList<LibraryRevision> Revisions(IReadOnlyList<DocumentRevisionInfo> saved, IReadOnlyList<NodeSnapshot> nodeHistory)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(nodeHistory);
        var names = nodeHistory.OrderBy(n => n.ValidFrom).ToList();
        return [.. saved.OrderByDescending(r => r.ValidFrom).Select(r =>
            new LibraryRevision(r, (names.LastOrDefault(n => n.ValidFrom <= r.ValidFrom) ?? names.FirstOrDefault())?.Name ?? ""))];
    }
}

/// <summary>One document in the library list, with what the page shows.</summary>
/// <param name="Document">The document.</param>
/// <param name="TypeName">Its type's name (the badge).</param>
/// <param name="OwnerText">"Scene “Opening”", with "(deleted)" if that is gone too; null for a top-level document.</param>
/// <param name="Where">Where it is, or where it was, as linked steps.</param>
public sealed record LibraryRow(LibraryDocument Document, string TypeName, string? OwnerText, IReadOnlyList<SearchPathStep> Where);

/// <summary>One saved revision in the middle pane: when, by whom, how long, and the name the document had then.</summary>
public sealed record LibraryRevision(DocumentRevisionInfo Info, string NameThen);
