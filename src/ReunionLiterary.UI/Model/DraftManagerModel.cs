using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The draft manager (F-90) as the page draws it: the current user's pending drafts, each with what the list shows and what can be
/// done with it, decided in C#. Drafts are private to their author (W-04.2), so these are only the signed-in user's own.
/// </summary>
public sealed class DraftManagerModel
{
    private readonly UniverseModel _model;
    private readonly IReadOnlyList<AutoSaveInfo> _drafts;
    private readonly IReadOnlyDictionary<Guid, string> _names;
    private readonly TimeZoneInfo _zone;

    public DraftManagerModel(UniverseModel model, IReadOnlyList<AutoSaveInfo> drafts, IReadOnlyDictionary<Guid, string> userNames, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(userNames);
        ArgumentNullException.ThrowIfNull(zone);
        _model = model;
        _drafts = drafts;
        _names = userNames;
        _zone = zone;
        Rows = [.. drafts.Select(Row)];
    }

    /// <summary>Every draft, newest first.</summary>
    public IReadOnlyList<DraftRow> Rows { get; }

    /// <summary>The row for a document, or null if it has no draft.</summary>
    public DraftRow? Find(Guid nodeId) => Rows.FirstOrDefault(r => r.Draft.NodeId == nodeId);

    /// <summary>The users to look up (whoever saved each document last), for <c>UserService.GetDisplayNamesAsync</c>.</summary>
    public static IEnumerable<Guid> UserIds(IEnumerable<AutoSaveInfo> drafts)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        return drafts.Select(d => d.CurrentSavedBy).Distinct();
    }

    private DraftRow Row(AutoSaveInfo draft)
    {
        var live = !draft.IsDeleted && _model.Node(draft.NodeId) is not null;
        var savedBy = _names.GetValueOrDefault(draft.CurrentSavedBy, "Someone");
        return new DraftRow(
            draft,
            _model.Type(draft.NodeTypeId).Name,
            DocumentLibraryModel.OwnerText(_model, draft.Owner),
            live ? _model.SearchPath(draft.NodeId) : _model.WhereDeletedFrom(draft.NodeTypeId, draft.Owner?.NodeId),
            draft.IsOutdated ? $"Saved by {savedBy} on {Formats.LocalDateTime(draft.CurrentSavedAt, _zone)}, after this draft began." : null,
            CanOverwrite: live && _model.CanWrite,
            WhyNot: draft.IsDeleted ? "The document is deleted, so its draft can only be discarded." : null);
    }
}

/// <summary>One draft in the manager.</summary>
/// <param name="Draft">The draft's details.</param>
/// <param name="TypeName">The document's type (the badge).</param>
/// <param name="OwnerText">"Scene “Opening”", or null.</param>
/// <param name="Where">Where the document is or was.</param>
/// <param name="OutdatedText">A warning that the document was saved since the draft began, or null.</param>
/// <param name="CanOverwrite">Whether the draft can replace the saved text: the document is live and the universe writable.</param>
/// <param name="WhyNot">Why it can't (a deleted document), or null.</param>
public sealed record DraftRow(
    AutoSaveInfo Draft,
    string TypeName,
    string? OwnerText,
    IReadOnlyList<SearchPathStep> Where,
    string? OutdatedText,
    bool CanOverwrite,
    string? WhyNot);
