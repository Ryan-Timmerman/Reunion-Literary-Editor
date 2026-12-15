using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// Whether the version history page offers "Restore this version" (F-47.5) for the selected revision, and what it says when it doesn't.
/// A view rule, so it lives here and the page only draws it.
/// </summary>
/// <param name="CanRestore">Whether the button is shown.</param>
/// <param name="Note">A sentence to show instead (or null): why it isn't offered, when the reason is worth saying.</param>
public sealed record HistoryRestore(bool CanRestore, string? Note)
{
    /// <summary>
    /// The offer for <paramref name="selected"/> given the document's <paramref name="current"/> revision: not in a read-only universe,
    /// not for the current revision itself, and not for text that is the same as the current (ignoring the whitespace the editor reformats).
    /// </summary>
    public static HistoryRestore For(bool canWrite, DocumentSnapshot selected, DocumentSnapshot? current)
    {
        ArgumentNullException.ThrowIfNull(selected);
        if (!canWrite || current is null || selected.RevisionId == current.RevisionId)
        {
            return new HistoryRestore(false, null);
        }

        return DocumentMetrics.SameContent(selected.ContentHtml, current.ContentHtml)
            ? new HistoryRestore(false, "This version has the same text as the current one.")
            : new HistoryRestore(true, null);
    }
}
