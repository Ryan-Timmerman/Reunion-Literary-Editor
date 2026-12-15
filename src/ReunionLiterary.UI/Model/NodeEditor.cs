using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The side panel's Name / Description / Tag edit (F-12, F-101): what the user typed, and the revision it
/// started from, for the optimistic check (W-04.6). Kept by the view page, so the edit can be applied when the
/// user selects another node or navigates away (UI layout decisions, "Unapplied edits").
/// </summary>
public sealed class NodeEditor
{
    /// <summary>The node being edited, as it was loaded.</summary>
    public NodeSnapshot? Node { get; private set; }

    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    public Tag Tag { get; set; } = Tag.Default;

    /// <summary>The dates as typed (ISO 8601 text, empty for none); only types with dates show them.</summary>
    public string Start { get; set; } = "";

    public string End { get; set; } = "";

    /// <summary>
    /// What the node's type says about dates, set by the page before it applies: with <see cref="NodeDateMode.None"/> the edit
    /// names no dates, so any the node still has (hidden) are kept.
    /// </summary>
    public NodeDateMode DateMode { get; set; }

    /// <summary>Why the last apply failed (a conflict names who changed the node), until the next load.</summary>
    public string? Problem { get; set; }

    /// <summary>Whether the fields differ from the loaded node, so Apply is needed.</summary>
    public bool IsDirty => Node is { } n && (Name != n.Name || Description != n.Description || Tag != n.Tag || Start != n.Start || End != n.End);

    /// <summary>Starts editing <paramref name="node"/>, dropping any pending edit.</summary>
    public void Load(NodeSnapshot? node)
    {
        Node = node;
        Name = node?.Name ?? "";
        Description = node?.Description ?? "";
        Tag = node?.Tag ?? Tag.Default;
        Start = node?.Start ?? "";
        End = node?.End ?? "";
        Problem = null;
    }

    /// <summary>
    /// After the model reloads: the node's new revision. A clean editor follows it; a dirty one keeps the
    /// user's fields and its old base revision, so applying still reports the conflict.
    /// </summary>
    public void Refresh(NodeSnapshot? current)
    {
        if (current is null || !IsDirty)
        {
            var problem = Problem;
            Load(current);
            Problem = current is null ? null : problem;
        }
    }

    /// <summary>
    /// After a conflict (W-04.6): bases the edit on <paramref name="current"/> while keeping what the user typed,
    /// so applying again replaces the other change knowingly, and Undo shows the other change.
    /// </summary>
    public void Rebase(NodeSnapshot current, string? problem)
    {
        Node = current;
        Problem = problem;
    }

    /// <summary>
    /// The edit to send: the name trimmed, the rest as typed. A type with no dates, or a single date, names no end, so a node
    /// that had one (its type was changed from "start and end") keeps it hidden instead of losing it on the next rename.
    /// </summary>
    public NodeEdit ToEdit() => DateMode == NodeDateMode.None
        ? new(Name.Trim(), Description, Tag)
        : new(Name.Trim(), Description, Tag, Start, DateMode == NodeDateMode.Period ? End : null);

    /// <summary>A name is required.</summary>
    public bool IsValid => !string.IsNullOrWhiteSpace(Name);
}
