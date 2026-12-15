using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Document content (A.4 "Save document", "Autosave", "Label a revision"; F-43, F-44, F-47).</summary>
public sealed class DocumentService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>The node's document at <paramref name="at"/> (or current); null if it has none then.</summary>
    public async Task<DocumentSnapshot?> GetAsync(Guid nodeId, DateTime? at = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var revision = await db.DocumentRevisions.AsNoTracking().AsOf(at).SingleOrDefaultAsync(r => r.NodeId == nodeId, ct).ConfigureAwait(false);
        return revision is null ? null : ToSnapshot(revision);
    }

    /// <summary>
    /// The word count of every document in the universe as it stood at <paramref name="at"/> (F-108.3), by node ID. A document
    /// whose node was deleted by then still appears (its revisions stay), so the caller keeps only the nodes that existed.
    /// Counts are the stored ones, computed by <c>WordCounter</c> when the revision was saved (R-13).
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, int>> GetWordCountsAsync(Guid universeId, DateTime? at = null, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.DocumentRevisions.AsNoTracking().AsOf(at).Where(r => r.UniverseId == universeId)
            .Select(r => new { r.NodeId, r.WordCount }).ToListAsync(ct).ConfigureAwait(false);
        return rows.ToDictionary(r => r.NodeId, r => r.WordCount);
    }


    /// <summary>
    /// The historical library (F-92.1): every document that ever had text saved in the universe, deleted or not, in no particular
    /// order (the viewer sorts and filters in C#). Each carries its latest name, who it belongs to, and how many revisions it has;
    /// the text itself is not read here (F-92.2): the revisions come from <see cref="GetRevisionsAsync"/> and each one's content
    /// from <see cref="GetRevisionAsync"/> when it is opened.
    /// </summary>
    public async Task<IReadOnlyList<LibraryDocument>> GetLibraryAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);

        var saves = await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId)
            .Select(r => new { r.NodeId, r.ValidFrom, r.ValidTo, r.WordCount }).ToListAsync(ct).ConfigureAwait(false);
        var perDocument = saves.GroupBy(s => s.NodeId).ToDictionary(g => g.Key, g => g.ToList());

        // The latest metadata revision of every node (the open one, which is a tombstone for a deleted node) and its type.
        var nodes = (await (
            from r in db.NodeRevisions.AsNoTracking()
            join n in db.Nodes on r.NodeId equals n.Id
            where r.UniverseId == universeId && r.ValidTo == null
            select new { r.NodeId, n.NodeTypeId, r.Name, r.ParentNodeId, r.IsDeleted }).ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(n => n.NodeId);

        var result = new List<LibraryDocument>(perDocument.Count);
        foreach (var (nodeId, revisions) in perDocument)
        {
            if (!nodes.TryGetValue(nodeId, out var node))
            {
                continue;
            }

            LibraryOwner? owner = null;
            if (node.ParentNodeId is { } parentId && nodes.TryGetValue(parentId, out var parent) && parent.ParentNodeId is not null)
            {
                // A parent that is the universe's root owns nothing worth naming: the document is at the top level.
                owner = new LibraryOwner(parent.NodeId, parent.NodeTypeId, Unprotect(universeId, parent.Name), parent.IsDeleted);
            }

            var latest = revisions.OrderByDescending(r => r.ValidFrom).First();
            result.Add(new LibraryDocument(
                nodeId, node.NodeTypeId, Unprotect(universeId, node.Name), node.IsDeleted, owner,
                revisions.Count, latest.WordCount,
                DateTime.SpecifyKind(revisions.Min(r => r.ValidFrom), DateTimeKind.Utc),
                DateTime.SpecifyKind(latest.ValidFrom, DateTimeKind.Utc)));
        }

        return result;
    }

    /// <summary>One revision of a document with its content (F-47.4): any revision, current or not.</summary>
    public async Task<DocumentSnapshot> GetRevisionAsync(Guid revisionId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var revision = await db.DocumentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == revisionId, ct).ConfigureAwait(false)
            ?? throw NotFound("document revision", revisionId);
        await EnsureAsync(revision.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        return ToSnapshot(revision);
    }

    /// <summary>
    /// Every saved revision of the node's document, oldest first, without content (F-47.1): the history list's rows.
    /// Content is read one revision at a time (<see cref="GetRevisionAsync"/>), so a long history stays cheap.
    /// </summary>
    public async Task<IReadOnlyList<DocumentRevisionInfo>> GetRevisionsAsync(Guid nodeId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var revisions = await db.DocumentRevisions.AsNoTracking().Where(r => r.NodeId == nodeId)
            .Select(r => new DocumentRevisionInfo(r.NodeId, r.Id, r.WordCount, r.ValidFrom, r.ValidTo, r.EditedBy))
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. revisions.OrderBy(r => r.ValidFrom)];
    }

    /// <summary>Every saved revision of the node's document with its content, oldest first (F-47).</summary>
    public async Task<IReadOnlyList<DocumentSnapshot>> GetHistoryAsync(Guid nodeId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var revisions = await db.DocumentRevisions.AsNoTracking().Where(r => r.NodeId == nodeId).ToListAsync(ct).ConfigureAwait(false);
        return [.. revisions.OrderBy(r => r.ValidFrom).Select(ToSnapshot)];
    }

    /// <summary>
    /// Saves new content (A.4 "Save document"): cleans the HTML, computes plain text and the word
    /// count in C# (R-13, A.13 rule 4), closes <paramref name="expectedRevisionId"/> and inserts the new
    /// revision, then deletes the user's draft. Fails with <see cref="DataErrorCode.Conflict"/> if
    /// someone saved since <paramref name="expectedRevisionId"/> was loaded.
    /// </summary>
    public async Task<DocumentSnapshot> SaveAsync(Guid expectedRevisionId, string html, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        EnsureNotTooLong(html);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var current = await db.DocumentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == expectedRevisionId, ct).ConfigureAwait(false)
            ?? throw NotFound("document revision", expectedRevisionId);
        await EnsureAsync(current.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        if (current.ValidTo is not null)
        {
            throw Conflict();
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, current.UniverseId, ct).ConfigureAwait(false);
        if ((await CurrentRevisionAsync(db, current.NodeId, ct).ConfigureAwait(false)).IsDeleted)
        {
            throw new DataException(DataErrorCode.Deleted, "The node is deleted.");
        }

        var clean = Deps.HtmlCleaner.Clean(html);
        var plainText = HtmlText.ToPlainText(clean);
        var now = WriteTime(current.ValidFrom);
        await CloseAsync(db.DocumentRevisions, current.Id, now, ct).ConfigureAwait(false);
        var next = new DocumentRevision
        {
            Id = NewId(),
            NodeId = current.NodeId,
            UniverseId = current.UniverseId,
            ContentHtml = Protect(current.UniverseId, clean),
            PlainText = Protect(current.UniverseId, plainText),
            WordCount = WordCounter.Count(plainText),
            ValidFrom = now,
            EditedBy = UserId,
        };
        db.DocumentRevisions.Add(next);
        QueueSearch(db, next, plainText);

        var userId = UserId;
        await db.DocumentAutoSaves.Where(a => a.NodeId == current.NodeId && a.UserId == userId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(next);
    }

    /// <summary>
    /// Stores the user's draft (A.4 "Autosave"): one per user per document, no revision.
    /// <paramref name="baseRevisionId"/> is the saved revision the draft started from. The HTML is
    /// cleaned like a save (A.2 <c>DocumentAutoSaves</c>), because drafts are shown again on restore.
    /// </summary>
    /// <returns>False if the stored draft already had this content, so nothing was written.</returns>
    public async Task<bool> AutoSaveAsync(Guid baseRevisionId, string html, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        EnsureNotTooLong(html);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var baseRevision = await db.DocumentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == baseRevisionId, ct).ConfigureAwait(false)
            ?? throw NotFound("document revision", baseRevisionId);
        await EnsureAsync(baseRevision.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);

        var clean = Deps.HtmlCleaner.Clean(html);
        var userId = UserId;
        var draft = await db.DocumentAutoSaves.SingleOrDefaultAsync(a => a.NodeId == baseRevision.NodeId && a.UserId == userId, ct).ConfigureAwait(false);
        if (draft is not null && draft.BaseDocumentRevisionId == baseRevisionId && Unprotect(draft.UniverseId, draft.ContentHtml) == clean)
        {
            return false;
        }

        if (draft is null)
        {
            draft = new DocumentAutoSave
            {
                Id = NewId(),
                NodeId = baseRevision.NodeId,
                UniverseId = baseRevision.UniverseId,
                UserId = userId,
                BaseDocumentRevisionId = baseRevisionId,
                ContentHtml = "",
            };
            db.DocumentAutoSaves.Add(draft);
        }

        draft.BaseDocumentRevisionId = baseRevisionId;
        draft.ContentHtml = Protect(baseRevision.UniverseId, clean);
        draft.WordCount = WordCounter.CountHtml(clean);
        draft.SavedAt = UtcTime.Now(Deps.Clock);
        await SaveAsync(db, ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>The current user's draft of a document, if any.</summary>
    public async Task<AutoSaveSnapshot?> GetAutoSaveAsync(Guid nodeId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var userId = UserId;
        var draft = await db.DocumentAutoSaves.AsNoTracking().SingleOrDefaultAsync(a => a.NodeId == nodeId && a.UserId == userId, ct).ConfigureAwait(false);
        return draft is null
            ? null
            : new AutoSaveSnapshot(draft.NodeId, draft.BaseDocumentRevisionId, Unprotect(draft.UniverseId, draft.ContentHtml), draft.WordCount, draft.SavedAt);
    }

    /// <summary>Throws away the current user's draft of a document (F-44 "discard").</summary>
    public async Task DiscardAutoSaveAsync(Guid nodeId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var userId = UserId;
        await db.DocumentAutoSaves.Where(a => a.NodeId == nodeId && a.UserId == userId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Labels a revision, replacing its live label (A.4 "Label a revision", F-47.2).</summary>
    public async Task<VersionLabel> LabelAsync(Guid documentRevisionId, string text, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var revision = await db.DocumentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == documentRevisionId, ct).ConfigureAwait(false)
            ?? throw NotFound("document revision", documentRevisionId);
        await EnsureAsync(revision.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var live = await db.DocumentVersionTags.AsNoTracking().Current().SingleOrDefaultAsync(t => t.DocumentRevisionId == documentRevisionId, ct).ConfigureAwait(false);
        var now = WriteTime(live is null ? [] : [live.ValidFrom]);
        if (live is not null)
        {
            await CloseAsync(db.DocumentVersionTags, live.Id, now, ct).ConfigureAwait(false);
        }

        var label = new DocumentVersionTag
        {
            Id = NewId(),
            DocumentRevisionId = documentRevisionId,
            UniverseId = revision.UniverseId,
            Text = Protect(revision.UniverseId, text),
            ValidFrom = now,
            EditedBy = UserId,
        };
        db.DocumentVersionTags.Add(label);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToLabel(label);
    }

    /// <summary>Removes a revision's live label, if it has one.</summary>
    public async Task RemoveLabelAsync(Guid documentRevisionId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var revision = await db.DocumentRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == documentRevisionId, ct).ConfigureAwait(false)
            ?? throw NotFound("document revision", documentRevisionId);
        await EnsureAsync(revision.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        var live = await db.DocumentVersionTags.AsNoTracking().Current().SingleOrDefaultAsync(t => t.DocumentRevisionId == documentRevisionId, ct).ConfigureAwait(false);
        if (live is not null)
        {
            await CloseAsync(db.DocumentVersionTags, live.Id, WriteTime(live.ValidFrom), ct).ConfigureAwait(false);
        }
    }

    /// <summary>The labels on a node's document revisions at <paramref name="at"/> (or current).</summary>
    public async Task<IReadOnlyList<VersionLabel>> GetLabelsAsync(Guid nodeId, DateTime? at = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var labels = await (
            from t in db.DocumentVersionTags.AsNoTracking().AsOf(at)
            join r in db.DocumentRevisions on t.DocumentRevisionId equals r.Id
            where r.NodeId == nodeId
            select t).ToListAsync(ct).ConfigureAwait(false);
        return [.. labels.OrderBy(t => t.ValidFrom).Select(ToLabel)];
    }

    // The editor sends the whole document on every change, and a SignalR message has a limit (Phase 0); imports
    // don't come through here, so an imported document longer than this can be read but not saved again.
    private static void EnsureNotTooLong(string html)
    {
        if (html.Length > DocumentMetrics.MaxHtmlLength)
        {
            throw new DataException(DataErrorCode.Invalid,
                $"This document is too long to save ({DocumentMetrics.MaxHtmlLength:N0} characters of formatted text at most). Split it into two documents.");
        }
    }

    private VersionLabel ToLabel(DocumentVersionTag t) =>
        new(t.Id, t.DocumentRevisionId, Unprotect(t.UniverseId, t.Text), t.ValidFrom, t.ValidTo, t.EditedBy);
}
