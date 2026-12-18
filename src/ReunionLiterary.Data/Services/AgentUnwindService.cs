using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>What an unwind covers (W-14.7).</summary>
public enum UnwindScope
{
    /// <summary>Items (names, descriptions, tags, places in the tree, deletions) and documents.</summary>
    Everything = 0,

    /// <summary>Document text only.</summary>
    DocumentsOnly = 1,
}

/// <summary>Why an unwind left an item alone.</summary>
public enum UnwindSkipReason
{
    /// <summary>A person changed it after the agent did, so their change would be lost: look at it by hand.</summary>
    ChangedByAPerson = 0,

    /// <summary>The agent made it, and a person has since added something under it.</summary>
    HasItemsAddedByAPerson = 1,
}

/// <summary>An item an unwind didn't touch, for the person to review (W-14.7).</summary>
public sealed record UnwindSkip(Guid NodeId, string Name, bool IsDocument, UnwindSkipReason Reason);

/// <summary>What an unwind did (or, as a preview, would do).</summary>
public sealed record UnwindResult(int ItemsRestored, int ItemsRemoved, int DocumentsRestored, IReadOnlyList<UnwindSkip> Skipped, bool IsPreview);

/// <summary>What a purge removed (W-14.7).</summary>
public sealed record PurgeResult(int NodeRevisions, int DocumentRevisions, int Nodes, int Skipped);

/// <summary>
/// Undoing what agents did (W-14.7). <see cref="UnwindAsync"/> puts items and documents back as they were at a time, by adding revisions,
/// so it is itself history that can be undone; only agents' changes are reverted, and anything a person changed since is left for them to
/// review. <see cref="PurgeAsync"/> then deletes the agents' revisions for good: the owner's choice, and the one exception to append-only history.
/// </summary>
public sealed class AgentUnwindService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>
    /// Reverts agents' changes made from <paramref name="since"/> on: any Editor (a person). With <paramref name="preview"/> it only says
    /// what it would do. An item an agent made is removed (deleted, so it can be undeleted); one it changed goes back to how it was.
    /// </summary>
    public async Task<UnwindResult> UnwindAsync(Guid universeId, DateTime since, UnwindScope scope = UnwindScope.Everything, bool preview = false, CancellationToken ct = default)
    {
        UtcTime.EnsureUtc(since);
        RequirePerson();
        await EnsureAsync(universeId, UniverseRole.Editor, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);

        var skipped = new List<UnwindSkip>();
        var nodeWrites = new List<(NodeRevision Current, NodeRevision Next, bool TextChanged)>();
        var removed = 0;
        if (scope == UnwindScope.Everything)
        {
            removed = await PlanNodesAsync(db, universeId, since, nodeWrites, skipped, ct).ConfigureAwait(false);
        }

        var documentWrites = await PlanDocumentsAsync(db, universeId, since, skipped, ct).ConfigureAwait(false);
        var result = new UnwindResult(nodeWrites.Count - removed, removed, documentWrites.Count, skipped, preview);
        if (preview || (nodeWrites.Count == 0 && documentWrites.Count == 0))
        {
            return result;
        }

        var now = WriteTime(nodeWrites.Select(w => w.Current.ValidFrom).Concat(documentWrites.Select(w => w.Current.ValidFrom)));
        foreach (var (current, next, textChanged) in nodeWrites)
        {
            await CloseAsync(db.NodeRevisions, current.Id, now, ct).ConfigureAwait(false);
            next.ValidFrom = now;
            db.NodeRevisions.Add(next);
            if (textChanged)
            {
                QueueSearch(db, next, Unprotect(universeId, next.Name), Unprotect(universeId, next.Description));
            }
        }

        foreach (var (current, target) in documentWrites)
        {
            await CloseAsync(db.DocumentRevisions, current.Id, now, ct).ConfigureAwait(false);
            var html = target is null ? "" : Unprotect(universeId, target.ContentHtml);
            var plain = target is null ? "" : Unprotect(universeId, target.PlainText);
            var next = new DocumentRevision
            {
                Id = NewId(),
                NodeId = current.NodeId,
                UniverseId = universeId,
                ContentHtml = Protect(universeId, html),
                PlainText = Protect(universeId, plain),
                WordCount = target?.WordCount ?? 0, // the count stored with that text (R-13: never counted again)
                ValidFrom = now,
                EditedBy = UserId,
                IsAgentUndo = true,
            };
            db.DocumentRevisions.Add(next);
            QueueSearch(db, next, plain);
        }

        await SaveAsync(db, ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Plans the item (metadata) part of an unwind: for each node an agent changed since <paramref name="since"/>, the revision to put back.
    /// Returns how many of the writes remove an item the agent made.
    /// </summary>
    private async Task<int> PlanNodesAsync(
        ReunionDbContext db, Guid universeId, DateTime since, List<(NodeRevision, NodeRevision, bool)> writes, List<UnwindSkip> skipped, CancellationToken ct)
    {
        var recent = await db.NodeRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && r.ValidFrom >= since)
            .ToListAsync(ct).ConfigureAwait(false);
        var candidates = recent.GroupBy(r => r.NodeId).Where(g => g.Any(r => r.AgentTokenId is not null)).ToList();
        if (candidates.Count == 0)
        {
            return 0;
        }

        var ids = candidates.Select(g => g.Key).ToList();
        var before = (await IdChunks.LoadAsync(ids, chunk => db.NodeRevisions.AsNoTracking()
                .Where(r => chunk.Contains(r.NodeId) && r.ValidFrom < since && r.ValidTo != null && r.ValidTo >= since).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId);

        // Items the agent made are removed; if a person has since put something live under one, it stays for them to decide.
        var made = candidates.Where(g => !before.ContainsKey(g.Key)).Select(g => g.Key).ToHashSet();
        var liveChildren = (await IdChunks.LoadAsync(made, chunk => db.NodeRevisions.AsNoTracking().Current()
                .Where(r => r.ParentNodeId != null && chunk.Contains(r.ParentNodeId.Value) && !r.IsDeleted).ToListAsync(ct)).ConfigureAwait(false));

        var removed = 0;
        foreach (var group in candidates)
        {
            var current = group.Single(r => r.ValidTo is null);
            if (current.IsAgentUndo)
            {
                continue; // already unwound
            }

            if (group.Any(r => r.AgentTokenId is null && !r.IsAgentUndo))
            {
                skipped.Add(new UnwindSkip(group.Key, Unprotect(universeId, current.Name), false, UnwindSkipReason.ChangedByAPerson));
                continue;
            }

            if (before.TryGetValue(group.Key, out var target))
            {
                var next = target.CopyAsNext(NewId(), default, UserId);
                next.IsAgentUndo = true;
                writes.Add((current, next, next.Name != current.Name || next.Description != current.Description));
                continue;
            }

            // Made by the agent. Children the agent also made go with it; anything else live under it keeps it.
            if (liveChildren.Any(c => c.ParentNodeId == group.Key && !(made.Contains(c.NodeId) && c.AgentTokenId is not null)))
            {
                skipped.Add(new UnwindSkip(group.Key, Unprotect(universeId, current.Name), false, UnwindSkipReason.HasItemsAddedByAPerson));
                continue;
            }

            if (!current.IsDeleted)
            {
                var tombstone = current.CopyAsNext(NewId(), default, UserId);
                tombstone.IsDeleted = true;
                tombstone.IsAgentUndo = true;
                writes.Add((current, tombstone, false));
                removed++;
            }
        }

        return removed;
    }

    /// <summary>Plans the document part: for each document an agent saved since <paramref name="since"/>, the text to put back (null: empty).</summary>
    private async Task<List<(DocumentRevision Current, DocumentRevision? Target)>> PlanDocumentsAsync(
        ReunionDbContext db, Guid universeId, DateTime since, List<UnwindSkip> skipped, CancellationToken ct)
    {
        var recent = await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && r.ValidFrom >= since)
            .Select(r => new { r.Id, r.NodeId, r.AgentTokenId, r.IsAgentUndo, r.ValidTo, r.ValidFrom }).ToListAsync(ct).ConfigureAwait(false);
        var candidates = recent.GroupBy(r => r.NodeId).Where(g => g.Any(r => r.AgentTokenId is not null)).ToList();
        var writes = new List<(DocumentRevision, DocumentRevision?)>();
        if (candidates.Count == 0)
        {
            return writes;
        }

        var ids = candidates.Select(g => g.Key).ToList();
        var currents = (await IdChunks.LoadAsync(ids, chunk => db.DocumentRevisions.AsNoTracking().Current().Where(r => chunk.Contains(r.NodeId)).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId);
        var before = (await IdChunks.LoadAsync(ids, chunk => db.DocumentRevisions.AsNoTracking()
                .Where(r => chunk.Contains(r.NodeId) && r.ValidFrom < since && r.ValidTo != null && r.ValidTo >= since).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId);
        var names = (await IdChunks.LoadAsync(ids, chunk => db.NodeRevisions.AsNoTracking().Current().Where(r => chunk.Contains(r.NodeId))
                .Select(r => new { r.NodeId, r.Name }).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId, r => r.Name);

        foreach (var group in candidates)
        {
            if (!currents.TryGetValue(group.Key, out var current) || current.IsAgentUndo)
            {
                continue; // gone, or already unwound
            }

            if (group.Any(r => r.AgentTokenId is null && !r.IsAgentUndo))
            {
                skipped.Add(new UnwindSkip(group.Key, Unprotect(universeId, names.GetValueOrDefault(group.Key, "")), true, UnwindSkipReason.ChangedByAPerson));
                continue;
            }

            writes.Add((current, before.GetValueOrDefault(group.Key)));
        }

        return writes;
    }

    /// <summary>
    /// Deletes agents' revisions from <paramref name="since"/> on, for good (W-14.7): the universe's owner only, on the server. Items a person
    /// changed after the agent are skipped, because their change builds on the agent's text. Recorded in <c>AgentPurges</c> (counts, no content).
    /// </summary>
    public async Task<PurgeResult> PurgeAsync(Guid universeId, DateTime since, CancellationToken ct = default)
    {
        UtcTime.EnsureUtc(since);
        RequirePerson();
        await EnsureAsync(universeId, UniverseRole.Owner, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        var counts = await db.PurgeAgentRevisionsAsync(universeId, since, ct).ConfigureAwait(false);
        db.Set<AgentPurge>().Add(new AgentPurge
        {
            Id = NewId(),
            UniverseId = universeId,
            Since = since,
            PurgedAt = UtcTime.Now(Deps.Clock),
            PurgedBy = UserId,
            NodeRevisionCount = counts.NodeRevisions,
            DocumentRevisionCount = counts.DocumentRevisions,
            NodeCount = counts.Nodes,
            SkippedCount = counts.Skipped,
        });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new PurgeResult(counts.NodeRevisions, counts.DocumentRevisions, counts.Nodes, counts.Skipped);
    }

    /// <summary>Undoing an agent is a person's job: an agent can't unwind or purge.</summary>
    private void RequirePerson()
    {
        if (Deps.User.AgentTokenId is not null || Deps.User.IsGuest)
        {
            throw new UniverseAccessDeniedException("Only a signed-in person can undo agents' changes.");
        }
    }
}
