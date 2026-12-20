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
    /// The documents of these nodes at <paramref name="at"/> (or current), by node ID; a node with no document then is left out.
    /// One read for many nodes, for exports (F-17, F-46) that would otherwise open a context per scene.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, DocumentSnapshot>> GetManyAsync(Guid universeId, IReadOnlyCollection<Guid> nodeIds, DateTime? at = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nodeIds);
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await IdChunks.LoadAsync(nodeIds, chunk =>
            db.DocumentRevisions.AsNoTracking().AsOf(at).Where(r => r.UniverseId == universeId && chunk.Contains(r.NodeId)).ToListAsync(ct)).ConfigureAwait(false);
        return rows.ToDictionary(r => r.NodeId, ToSnapshot);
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
    /// The historical library (F-92.1): every document in the universe, deleted or not (one never written in too: creating a document writes an empty first revision), in no particular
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
            .Select(r => new DocumentRevisionInfo(r.NodeId, r.Id, r.WordCount, r.ValidFrom, r.ValidTo, r.EditedBy, r.AgentTokenId))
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
    /// revision, then deletes the user's draft (not when an agent saves, W-14.5). Fails with <see cref="DataErrorCode.Conflict"/> if
    /// someone saved since <paramref name="expectedRevisionId"/> was loaded.
    /// </summary>
    public Task<DocumentSnapshot> SaveAsync(Guid expectedRevisionId, string html, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        return SaveCoreAsync(expectedRevisionId, html, keepDraft: false, useDraftSavedAt: null, ct);
    }

    /// <summary>
    /// The one save. <paramref name="html"/> is the new text, or null to save the user's own draft, which is then read inside the save's
    /// transaction and must still be the one saved at <paramref name="useDraftSavedAt"/> (the draft the caller was shown), or it fails with
    /// <see cref="DataErrorCode.Conflict"/>. The user's draft is deleted in the same transaction unless <paramref name="keepDraft"/>.
    /// </summary>
    private async Task<DocumentSnapshot> SaveCoreAsync(Guid expectedRevisionId, string? html, bool keepDraft, DateTime? useDraftSavedAt, CancellationToken ct)
    {
        if (html is not null)
        {
            EnsureNotTooLong(html);
        }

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

        var userId = UserId;
        if (useDraftSavedAt is { } shown)
        {
            var draft = await db.DocumentAutoSaves.AsNoTracking().SingleOrDefaultAsync(a => a.NodeId == current.NodeId && a.UserId == userId, ct).ConfigureAwait(false)
                ?? throw NotFound("draft", current.NodeId);
            if (draft.SavedAt.Ticks != shown.Ticks)
            {
                throw DraftChanged();
            }

            html = Unprotect(draft.UniverseId, draft.ContentHtml);
        }

        var clean = Deps.HtmlCleaner.Clean(html!);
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

        // An agent acts as its user but has no drafts (W-14.5): the user's draft is their unsaved text, never the agent's to delete.
        if (!keepDraft && Deps.User.AgentTokenId is null)
        {
            await db.DocumentAutoSaves.Where(a => a.NodeId == current.NodeId && a.UserId == userId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        }

        await SaveAsync(db, ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(next);
    }

    private static DataException DraftChanged() =>
        new(DataErrorCode.Conflict, "The draft was changed since it was shown. Reload the drafts and look again.");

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

    /// <summary>
    /// The current user's pending drafts in a universe (F-90.1), newest first, without their text. Drafts are private to their author
    /// (W-04.2), so this never lists anyone else's, whatever the caller's role. Each carries the document's latest name, owner and deleted state
    /// and its current saved revision, so the manager can say a draft is out of date.
    /// </summary>
    public async Task<IReadOnlyList<AutoSaveInfo>> GetAutoSavesAsync(Guid universeId, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var userId = UserId;
        var drafts = await db.DocumentAutoSaves.AsNoTracking().Where(a => a.UniverseId == universeId && a.UserId == userId)
            .Select(a => new { a.NodeId, a.BaseDocumentRevisionId, a.WordCount, a.SavedAt }).ToListAsync(ct).ConfigureAwait(false);
        if (drafts.Count == 0)
        {
            return [];
        }

        var nodeIds = drafts.Select(d => d.NodeId).ToList();
        var documents = (await IdChunks.LoadAsync(nodeIds, chunk =>
                db.DocumentRevisions.AsNoTracking().Where(r => r.ValidTo == null && chunk.Contains(r.NodeId))
                    .Select(r => new { r.NodeId, r.Id, r.WordCount, r.ValidFrom, r.EditedBy }).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId);
        var nodes = (await IdChunks.LoadAsync(nodeIds, chunk => NodesAsync(db, chunk, ct)).ConfigureAwait(false)).ToDictionary(n => n.NodeId);
        var parents = (await IdChunks.LoadAsync(nodes.Values.Where(n => n.ParentNodeId is not null).Select(n => n.ParentNodeId!.Value).Distinct(),
            chunk => NodesAsync(db, chunk, ct)).ConfigureAwait(false)).ToDictionary(n => n.NodeId);

        var result = new List<AutoSaveInfo>(drafts.Count);
        foreach (var draft in drafts)
        {
            if (!documents.TryGetValue(draft.NodeId, out var document) || !nodes.TryGetValue(draft.NodeId, out var node))
            {
                continue;
            }

            LibraryOwner? owner = null;
            if (node.ParentNodeId is { } parentId && parents.TryGetValue(parentId, out var parent) && parent.ParentNodeId is not null)
            {
                owner = new LibraryOwner(parent.NodeId, parent.NodeTypeId, Unprotect(universeId, parent.Name), parent.IsDeleted);
            }

            result.Add(new AutoSaveInfo(
                draft.NodeId, node.NodeTypeId, Unprotect(universeId, node.Name), node.IsDeleted, owner,
                draft.BaseDocumentRevisionId, document.Id, document.WordCount,
                DateTime.SpecifyKind(document.ValidFrom, DateTimeKind.Utc), document.EditedBy,
                draft.WordCount, DateTime.SpecifyKind(draft.SavedAt, DateTimeKind.Utc)));
        }

        return [.. result.OrderByDescending(a => a.SavedAt).ThenBy(a => a.NodeId)];
    }

    /// <summary>The latest metadata revision (the open one, a tombstone for a deleted node) of each node, with its type.</summary>
    private static Task<List<LatestNode>> NodesAsync(ReunionDbContext db, Guid[] ids, CancellationToken ct) => (
        from r in db.NodeRevisions.AsNoTracking()
        join n in db.Nodes on r.NodeId equals n.Id
        where r.ValidTo == null && ids.Contains(r.NodeId)
        select new LatestNode(r.NodeId, n.NodeTypeId, r.Name, r.ParentNodeId, r.IsDeleted)).ToListAsync(ct);

    private sealed record LatestNode(Guid NodeId, Guid NodeTypeId, string Name, Guid? ParentNodeId, bool IsDeleted);

    /// <summary>
    /// "Overwrite current doc with autosave" (F-90.3): saves the current user's draft of the document as a new revision, checked against
    /// <paramref name="expectedRevisionId"/>, the revision the caller was shown as current, so a save made since fails with
    /// <see cref="DataErrorCode.Conflict"/> instead of being replaced unseen. <paramref name="expectedDraftSavedAt"/> is the
    /// <see cref="AutoSaveInfo.SavedAt"/> of the draft the caller was shown: autosave rewrites the one draft in place, so if it was written
    /// since, this fails with <see cref="DataErrorCode.Conflict"/> rather than saving text nobody looked at. The draft is read and deleted
    /// in the same transaction as the save, and the replaced text stays in the history.
    /// </summary>
    public async Task<DocumentSnapshot> OverwriteWithAutoSaveAsync(Guid nodeId, Guid expectedRevisionId, DateTime expectedDraftSavedAt, CancellationToken ct = default)
    {
        var expected = await GetRevisionAsync(expectedRevisionId, ct).ConfigureAwait(false);
        if (expected.NodeId != nodeId)
        {
            throw NotFound("document revision of this document", expectedRevisionId);
        }

        return await SaveCoreAsync(expectedRevisionId, null, keepDraft: false, expectedDraftSavedAt, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// "Restore this version" (F-47.5, W-10): makes an earlier revision's text the current one. It is an ordinary save of that text, so
    /// nothing is rewritten: the revision it replaces and every other stay in the history, and the restored text becomes the newest
    /// revision. Checked against <paramref name="expectedCurrentRevisionId"/>, the revision the caller was shown as current, so a save made
    /// since fails with <see cref="DataErrorCode.Conflict"/>. Both revisions must be of one document; restoring the current text (or text
    /// that is the same as it, ignoring the whitespace the editor reformats) is refused with <see cref="DataErrorCode.Invalid"/>.
    /// Unlike other saves it keeps the user's draft of the document: the draft keeps its old base revision, so it shows as out of date and
    /// saving it goes through the usual conflict screen, but text typed since the page was opened is never deleted unseen.
    /// </summary>
    public async Task<DocumentSnapshot> RestoreRevisionAsync(Guid revisionId, Guid expectedCurrentRevisionId, CancellationToken ct = default)
    {
        var source = await GetRevisionAsync(revisionId, ct).ConfigureAwait(false);
        var expected = await GetRevisionAsync(expectedCurrentRevisionId, ct).ConfigureAwait(false);
        if (source.NodeId != expected.NodeId)
        {
            throw NotFound("document revision of this document", revisionId);
        }

        if (DocumentMetrics.SameContent(source.ContentHtml, expected.ContentHtml))
        {
            // "Current" is only what the caller believes: if a save has happened since, that's the thing to say.
            var current = await GetAsync(expected.NodeId, ct: ct).ConfigureAwait(false);
            if (current is not null && current.RevisionId != expectedCurrentRevisionId)
            {
                throw new DataException(DataErrorCode.Conflict, "The document was saved since you read it.");
            }

            throw new DataException(DataErrorCode.Invalid, "That version is the same as the current one.");
        }

        return await SaveCoreAsync(expectedCurrentRevisionId, source.ContentHtml, keepDraft: true, useDraftSavedAt: null, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Throws away the current user's draft of a document (F-44 "discard"). With <paramref name="expectedSavedAt"/>, the
    /// <see cref="AutoSaveInfo.SavedAt"/> of the draft the caller was shown (the draft manager, F-90), it deletes only that draft and
    /// fails with <see cref="DataErrorCode.Conflict"/> if it was rewritten or is already gone, because a draft has no history to get back.
    /// </summary>
    public async Task DiscardAutoSaveAsync(Guid nodeId, DateTime? expectedSavedAt = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var userId = UserId;
        var drafts = db.DocumentAutoSaves.Where(a => a.NodeId == nodeId && a.UserId == userId);
        if (expectedSavedAt is { } shown)
        {
            var found = await drafts.AsNoTracking().Select(a => new { a.Id, a.SavedAt }).SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (found is null || found.SavedAt.Ticks != shown.Ticks)
            {
                throw DraftChanged();
            }

            // Delete by id and time so a rewrite between the check and the delete deletes nothing.
            var savedAt = found.SavedAt;
            if (await db.DocumentAutoSaves.Where(a => a.Id == found.Id && a.SavedAt == savedAt).ExecuteDeleteAsync(ct).ConfigureAwait(false) == 0)
            {
                throw DraftChanged();
            }

            return;
        }

        await drafts.ExecuteDeleteAsync(ct).ConfigureAwait(false);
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
            await EndLabelAsync(db, live.Id, now, ct).ConfigureAwait(false);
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
            await EndLabelAsync(db, live.Id, WriteTime(live.ValidFrom), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Closes a live label, recording the agent that did, if one (W-14.6).</summary>
    private async Task EndLabelAsync(ReunionDbContext db, Guid labelId, DateTime now, CancellationToken ct)
    {
        var agent = Deps.User.AgentTokenId;
        var closed = await db.DocumentVersionTags.Where(t => t.Id == labelId && t.ValidTo == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ValidTo, now).SetProperty(t => t.EndedByAgentTokenId, agent), ct).ConfigureAwait(false);
        if (closed != 1)
        {
            throw Conflict();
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
        new(t.Id, t.DocumentRevisionId, Unprotect(t.UniverseId, t.Text), t.ValidFrom, t.ValidTo, t.EditedBy, t.AgentTokenId);
}
