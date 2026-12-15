using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The delete log (F-91) as the page draws it: one row per delete action, newest first, with what the page needs decided in C#
/// (UI layout decisions: view rules live in the model, components only draw them): where the item was, what went with it, who
/// deleted and restored it, and whether it can be restored now and, if not, why (W-10).
/// </summary>
public sealed class DeleteLogModel
{
    private readonly UniverseModel _model;
    private readonly IReadOnlyList<DeleteAction> _actions;
    private readonly IReadOnlyDictionary<Guid, string> _names;

    public DeleteLogModel(UniverseModel model, IReadOnlyList<DeleteAction> actions, IReadOnlyDictionary<Guid, string> userNames)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(userNames);
        _model = model;
        _actions = actions;
        _names = userNames;
        Rows = [.. actions.Select(Row)];
    }

    /// <summary>Every entry, newest first.</summary>
    public IReadOnlyList<DeleteLogRow> Rows { get; }

    /// <summary>Entries that can still be restored or are blocked (not yet restored).</summary>
    public int StillDeleted => Rows.Count(r => !r.Action.IsRestored);

    /// <summary>The entries to list: those still deleted, and with <paramref name="includeRestored"/> the restored ones too.</summary>
    public IEnumerable<DeleteLogRow> Visible(bool includeRestored) => includeRestored ? Rows : Rows.Where(r => !r.Action.IsRestored);

    /// <summary>The users to look up (everyone who deleted or restored something), for <c>UserService.GetDisplayNamesAsync</c>.</summary>
    public static IEnumerable<Guid> UserIds(IEnumerable<DeleteAction> actions) =>
        actions.SelectMany(a => a.RestoredBy is { } restorer ? new[] { a.DeletedBy, restorer } : [a.DeletedBy]).Distinct();

    private DeleteLogRow Row(DeleteAction action)
    {
        var type = _model.Type(action.NodeTypeId);
        var blocker = action.IsRestored ? null : BlockedBy(action);
        return new DeleteLogRow(
            action,
            type.Name,
            _model.WhereDeletedFrom(action.NodeTypeId, action.ParentNodeId),
            Contents(action),
            action.Items.Select(i => new DeletedItemRow(_model.Type(i.NodeTypeId).Name, i.Name, _model.Type(i.NodeTypeId).SortOrder))
                .OrderBy(i => i.Order).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            _names.GetValueOrDefault(action.DeletedBy, "Someone"),
            action.RestoredBy is { } restorer ? _names.GetValueOrDefault(restorer, "Someone") : null,
            CanRestore: !action.IsRestored && blocker is null && _model.CanWrite,
            WhyNot: action.IsRestored ? null : blocker,
            RestoredNode: action.IsRestored ? _model.Node(action.NodeId) : null);
    }

    /// <summary>What went with the top node, by type in the structure's order: "1 Chapter, 3 Scenes, 3 Story Texts"; null if nothing did.</summary>
    private string? Contents(DeleteAction action)
    {
        if (action.Items.Count == 0)
        {
            return null;
        }

        var parts = action.Items
            .GroupBy(i => i.NodeTypeId)
            .Select(g => (Type: _model.Type(g.Key), Count: g.Count()))
            .OrderBy(g => g.Type.SortOrder)
            .Select(g => g.Count == 1 ? $"1 {g.Type.Name}" : $"{g.Count} {g.Type.PluralName}");
        return string.Join(", ", parts);
    }

    /// <summary>
    /// Why this entry can't come back yet: its parent is itself deleted (an undelete needs a live parent), and the sentence names
    /// the entry that has to be restored first when the log knows it. Null when its parent is live (or it was at the top).
    /// </summary>
    private string? BlockedBy(DeleteAction action)
    {
        if (action.ParentNodeId is not { } parentId || parentId == _model.Root.NodeId || _model.Node(parentId) is not null)
        {
            return null;
        }

        var holder = _actions.Where(a => !a.IsRestored && (a.NodeId == parentId || a.Items.Any(i => i.NodeId == parentId)))
            .OrderByDescending(a => a.DeletedAt).FirstOrDefault();
        var parentName = holder?.NodeId == parentId ? holder.Name : holder?.Items.FirstOrDefault(i => i.NodeId == parentId)?.Name;
        return parentName is null
            ? "What it was inside is deleted. Restore that first."
            : $"It was inside “{parentName}”, which is deleted. Restore that first.";
    }
}

/// <summary>One entry of the delete log, with what the page shows and offers (<see cref="DeleteLogModel"/>).</summary>
/// <param name="Action">The delete action.</param>
/// <param name="TypeName">The top node's type.</param>
/// <param name="Where">Where it was, from its view down to its parent.</param>
/// <param name="Contents">What went with it ("2 Scenes, 2 Story Texts"), or null if nothing.</param>
/// <param name="Items">The same, one by one, by type then name.</param>
/// <param name="DeletedBy">Who deleted it.</param>
/// <param name="RestoredBy">Who restored it, if it was.</param>
/// <param name="CanRestore">Whether a restore button is offered: not restored, the parent is live, and the universe is writable.</param>
/// <param name="WhyNot">Why it can't be restored yet (its parent is deleted), or null.</param>
/// <param name="RestoredNode">The live node, for an entry that was restored and still exists, so the page can link to it.</param>
public sealed record DeleteLogRow(
    DeleteAction Action,
    string TypeName,
    IReadOnlyList<SearchPathStep> Where,
    string? Contents,
    IReadOnlyList<DeletedItemRow> Items,
    string DeletedBy,
    string? RestoredBy,
    bool CanRestore,
    string? WhyNot,
    NodeSnapshot? RestoredNode);

/// <summary>One thing inside a delete-log entry: its type's name and its own, and the type's place in the structure (for ordering).</summary>
public sealed record DeletedItemRow(string TypeName, string Name, int Order);
