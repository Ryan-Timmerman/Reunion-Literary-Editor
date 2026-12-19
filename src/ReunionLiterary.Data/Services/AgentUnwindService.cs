using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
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

    /// <summary>Removing it (or putting it back as deleted) would hide something under it that stays, such as an item a person added.</summary>
    HasItemsAddedByAPerson = 1,

    /// <summary>Its old place is no longer valid: the parent it had is deleted now, or putting it back would put it inside itself.</summary>
    OldPlaceNoLongerValid = 2,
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
    /// what it would do. An item an agent made is removed (deleted, so it can be undeleted); one it changed goes back to how it was just
    /// before the agent's first change, with the links the agent's delete ended. A protected universe (F-05) is refused unless the caller
    /// says it is unlocked (<paramref name="protectionUnlocked"/>: the UI passes whether the universe is writable for this session).
    /// </summary>
    public async Task<UnwindResult> UnwindAsync(
        Guid universeId, DateTime since, UnwindScope scope = UnwindScope.Everything, bool preview = false, bool protectionUnlocked = false, CancellationToken ct = default)
    {
        UtcTime.EnsureUtc(since);
        RequirePerson();
        await EnsureAsync(universeId, UniverseRole.Editor, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        await EnsureUnlockedAsync(db, universeId, protectionUnlocked, ct).ConfigureAwait(false);

        var skipped = new List<UnwindSkip>();
        var plan = scope == UnwindScope.Everything ? await PlanNodesAsync(db, universeId, since, skipped, ct).ConfigureAwait(false) : NodePlan.Empty;
        var documentWrites = await PlanDocumentsAsync(db, universeId, since, plan.KeptMade, skipped, ct).ConfigureAwait(false);
        var result = new UnwindResult(plan.Writes.Count - plan.Removed, plan.Removed, documentWrites.Count, skipped, preview);
        if (preview)
        {
            return result;
        }

        var reopened = await PlanReopenedReferencesAsync(db, universeId, plan, ct).ConfigureAwait(false);
        if (plan.Writes.Count == 0 && documentWrites.Count == 0 && reopened.Count == 0)
        {
            return result;
        }

        var now = WriteTime(plan.Writes.Select(w => w.Current.ValidFrom)
            .Concat(documentWrites.Select(w => w.Current.ValidFrom))
            .Concat(reopened.Select(r => r.ValidTo!.Value)));
        foreach (var (current, next, textChanged) in plan.Writes)
        {
            await CloseAsync(db.NodeRevisions, current.Id, now, ct).ConfigureAwait(false);
            next.ValidFrom = now;
            db.NodeRevisions.Add(next);
            if (textChanged)
            {
                QueueSearch(db, next, Unprotect(universeId, next.Name), Unprotect(universeId, next.Description));
            }
        }

        // A link the agent's delete ended starts a new lifetime (A.1 reference rows: re-adding inserts a new row).
        foreach (var ended in reopened)
        {
            db.NodeReferences.Add(new NodeReference
            {
                Id = NewId(),
                UniverseId = universeId,
                SourceNodeId = ended.SourceNodeId,
                TargetNodeId = ended.TargetNodeId,
                ReferenceTypeId = ended.ReferenceTypeId,
                StartText = ended.StartText, // stored values copied as they are, like a revision's copy (A.13)
                EndText = ended.EndText,
                ValidFrom = now,
                CreatedBy = UserId,
            });
        }

        foreach (var (current, target) in documentWrites)
        {
            await CloseAsync(db.DocumentRevisions, current.Id, now, ct).ConfigureAwait(false);

            // The stored text is copied as it is (like a node revision's copy), so purge can tell an unwind that put back an agent's text.
            var next = new DocumentRevision
            {
                Id = NewId(),
                NodeId = current.NodeId,
                UniverseId = universeId,
                ContentHtml = target?.ContentHtml ?? Protect(universeId, ""),
                PlainText = target?.PlainText ?? Protect(universeId, ""),
                WordCount = target?.WordCount ?? 0, // the count stored with that text (R-13: never counted again)
                ValidFrom = now,
                EditedBy = UserId,
                IsAgentUndo = true,
            };
            db.DocumentRevisions.Add(next);
            QueueSearch(db, next, target is null ? "" : Unprotect(universeId, target.PlainText));
        }

        await SaveAsync(db, ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>The item part of an unwind: the revisions to write, which of them remove an agent-made item, and the agent-made items kept.</summary>
    private sealed record NodePlan(
        List<(NodeRevision Current, NodeRevision Next, bool TextChanged)> Writes,
        int Removed,
        HashSet<Guid> KeptMade,
        List<(Guid NodeId, List<DateTime> AgentDeletes)> Handled,
        Dictionary<Guid, (Guid? Parent, bool Live)> Planned)
    {
        public static NodePlan Empty { get; } = new([], 0, [], [], []);
    }

    /// <summary>The revision that was current just before <paramref name="at"/>, from <paramref name="revisions"/> of one node; null if none.</summary>
    private static T? Before<T>(IEnumerable<T> revisions, DateTime at)
        where T : class, IVersioned =>
        revisions.Where(r => r.ValidFrom < at && r.ValidTo >= at).MaxBy(r => r.ValidFrom);

    /// <summary>
    /// Plans the item (metadata) part of an unwind. For each node an agent changed since <paramref name="since"/>, the state just before
    /// the agent's first change there is put back; only a person's change after that first change keeps the item (W-14.7). The plan is
    /// checked against the tree it would make: an item never goes back under a parent that is gone or inside itself, and an item the agent
    /// made stays while anything that stays is under it (repeated until nothing changes, since keeping one item can keep its parent).
    /// </summary>
    private async Task<NodePlan> PlanNodesAsync(ReunionDbContext db, Guid universeId, DateTime since, List<UnwindSkip> skipped, CancellationToken ct)
    {
        var recent = await db.NodeRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && r.ValidFrom >= since)
            .ToListAsync(ct).ConfigureAwait(false);
        var candidates = recent.GroupBy(r => r.NodeId).Where(g => g.Any(r => r.AgentTokenId is not null)).ToList();
        if (candidates.Count == 0)
        {
            return NodePlan.Empty;
        }

        var ids = candidates.Select(g => g.Key).ToList();
        var earlier = (await IdChunks.LoadAsync(ids, chunk => db.NodeRevisions.AsNoTracking()
                .Where(r => chunk.Contains(r.NodeId) && r.ValidFrom < since && r.ValidTo != null && r.ValidTo >= since).ToListAsync(ct)).ConfigureAwait(false))
            .ToLookup(r => r.NodeId);

        // Every item's place now; the plan below overrides the candidates'.
        var tree = (await db.NodeRevisions.AsNoTracking().Current().Where(r => r.UniverseId == universeId)
                .Select(r => new { r.NodeId, r.ParentNodeId, r.IsDeleted }).ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId, r => (Parent: r.ParentNodeId, Live: !r.IsDeleted));

        var restores = new Dictionary<Guid, (NodeRevision Current, NodeRevision Target)>();
        var removals = new Dictionary<Guid, NodeRevision>();
        var keptMade = new HashSet<Guid>();
        var handled = new List<(Guid, List<DateTime>)>();
        var currents = new Dictionary<Guid, NodeRevision>();
        foreach (var group in candidates)
        {
            var current = group.Single(r => r.ValidTo is null);
            currents[group.Key] = current;
            var first = group.Where(r => r.AgentTokenId is not null).Min(r => r.ValidFrom);
            var target = Before(group.Concat(earlier[group.Key]), first);
            if (group.Any(r => r.AgentTokenId is null && !r.IsAgentUndo && r.ValidFrom > first))
            {
                skipped.Add(new UnwindSkip(group.Key, Unprotect(universeId, current.Name), false, UnwindSkipReason.ChangedByAPerson));
                if (target is null)
                {
                    keptMade.Add(group.Key);
                }

                continue;
            }

            var agentDeletes = group.Where(r => r.AgentTokenId is not null && r.IsDeleted && r.ValidFrom >= first).Select(r => r.ValidFrom).ToList();
            handled.Add((group.Key, agentDeletes));
            if (target is null)
            {
                if (!current.IsDeleted)
                {
                    removals[group.Key] = current; // made by the agent
                }
            }
            else if (!SameState(universeId, current, target))
            {
                restores[group.Key] = (current, target); // an earlier unwind may have put it back already
            }
        }

        // Check the plan against the tree it makes, dropping what can't be done until nothing changes.
        var planned = new Dictionary<Guid, (Guid? Parent, bool Live)>(tree);
        void Plan()
        {
            foreach (var (id, (_, target)) in restores)
            {
                planned[id] = (target.ParentNodeId, !target.IsDeleted);
            }

            foreach (var id in removals.Keys)
            {
                planned[id] = (planned[id].Parent, false);
            }
        }

        void Drop(Guid id, UnwindSkipReason reason)
        {
            planned[id] = tree[id];
            skipped.Add(new UnwindSkip(id, Unprotect(universeId, currents[id].Name), false, reason));
            handled.RemoveAll(h => h.Item1 == id);
        }

        for (var changed = true; changed;)
        {
            changed = false;
            Plan();
            var liveChildren = planned.Where(p => p.Value.Live && p.Value.Parent is not null).ToLookup(p => p.Value.Parent!.Value, p => p.Key);
            foreach (var id in removals.Keys.ToList())
            {
                if (liveChildren[id].Any())
                {
                    removals.Remove(id);
                    keptMade.Add(id);
                    Drop(id, UnwindSkipReason.HasItemsAddedByAPerson);
                    changed = true;
                }
            }

            foreach (var (id, (current, target)) in restores.ToList())
            {
                UnwindSkipReason? problem = null;
                if (target.IsDeleted)
                {
                    if (!current.IsDeleted && liveChildren[id].Any())
                    {
                        problem = UnwindSkipReason.HasItemsAddedByAPerson;
                    }
                }
                else if (target.ParentNodeId is { } parent && (!planned.TryGetValue(parent, out var p) || !p.Live || IsInside(planned, parent, id)))
                {
                    problem = UnwindSkipReason.OldPlaceNoLongerValid;
                }

                if (problem is { } reason)
                {
                    restores.Remove(id);
                    Drop(id, reason);
                    changed = true;
                }
            }
        }

        var writes = new List<(NodeRevision, NodeRevision, bool)>();
        foreach (var (current, target) in restores.Values)
        {
            var next = target.CopyAsNext(NewId(), default, UserId);
            next.IsAgentUndo = true;
            writes.Add((current, next, !SameText(universeId, next.Name, current.Name) || !SameText(universeId, next.Description, current.Description)));
        }

        foreach (var current in removals.Values)
        {
            var tombstone = current.CopyAsNext(NewId(), default, UserId);
            tombstone.IsDeleted = true;
            tombstone.IsAgentUndo = true;
            writes.Add((current, tombstone, false));
        }

        return new NodePlan(writes, removals.Count, keptMade, handled, planned);
    }

    /// <summary>Whether <paramref name="nodeId"/> is <paramref name="parent"/> or one of its ancestors in the planned tree.</summary>
    private static bool IsInside(Dictionary<Guid, (Guid? Parent, bool Live)> planned, Guid parent, Guid nodeId)
    {
        Guid? ancestor = parent;
        for (var depth = 0; ancestor is { } id; depth++)
        {
            if (id == nodeId || depth > TreeQuery.MaxDepth)
            {
                return true;
            }

            ancestor = planned.TryGetValue(id, out var p) ? p.Parent : null;
        }

        return false;
    }

    private bool SameText(Guid universeId, string a, string b) => a == b || Unprotect(universeId, a) == Unprotect(universeId, b);

    /// <summary>Whether two revisions of a node say the same thing (so putting one back would change nothing).</summary>
    private bool SameState(Guid universeId, NodeRevision a, NodeRevision b) =>
        a.ParentNodeId == b.ParentNodeId && a.Sort == b.Sort && a.IsDeleted == b.IsDeleted
        && a.TagShape == b.TagShape && a.TagFill == b.TagFill && a.TagStroke == b.TagStroke && a.TagBackground == b.TagBackground
        && SameText(universeId, a.Name, b.Name) && SameText(universeId, a.Description, b.Description)
        && UnprotectDate(universeId, a.StartText) == UnprotectDate(universeId, b.StartText)
        && UnprotectDate(universeId, a.EndText) == UnprotectDate(universeId, b.EndText);

    /// <summary>
    /// The links an agent's delete ended (A.4 "Delete node": closed at the tombstone's time) on items the unwind puts back or leaves live,
    /// to start again: only when both ends stay live, the reference type isn't archived and no live link of that type joins them.
    /// </summary>
    private static async Task<List<NodeReference>> PlanReopenedReferencesAsync(ReunionDbContext db, Guid universeId, NodePlan plan, CancellationToken ct)
    {
        var deletes = plan.Handled.Where(h => h.AgentDeletes.Count > 0 && plan.Planned.TryGetValue(h.NodeId, out var p) && p.Live)
            .ToDictionary(h => h.NodeId, h => h.AgentDeletes.ToHashSet());
        if (deletes.Count == 0)
        {
            return [];
        }

        var since = deletes.Values.SelectMany(d => d).Min();
        var nodeIds = deletes.Keys.ToList();
        var links = (await IdChunks.LoadAsync(nodeIds, chunk => db.NodeReferences.AsNoTracking()
                .Where(r => r.UniverseId == universeId && r.ValidTo != null && r.ValidTo >= since && (chunk.Contains(r.SourceNodeId) || chunk.Contains(r.TargetNodeId)))
                .ToListAsync(ct)).ConfigureAwait(false))
            .DistinctBy(r => r.Id)
            .Where(r => EndedByAgent(r.SourceNodeId, r.ValidTo!.Value) || EndedByAgent(r.TargetNodeId, r.ValidTo!.Value))
            .Where(r => Live(r.SourceNodeId) && Live(r.TargetNodeId))
            .ToList();
        if (links.Count == 0)
        {
            return [];
        }

        var archived = await db.ReferenceTypes.AsNoTracking().Where(t => t.UniverseId == universeId && t.IsArchived).Select(t => t.Id).ToListAsync(ct).ConfigureAwait(false);
        var live = (await IdChunks.LoadAsync(nodeIds, chunk => db.NodeReferences.AsNoTracking()
                .Where(r => r.UniverseId == universeId && r.ValidTo == null && (chunk.Contains(r.SourceNodeId) || chunk.Contains(r.TargetNodeId)))
                .Select(r => new { r.SourceNodeId, r.TargetNodeId, r.ReferenceTypeId }).ToListAsync(ct)).ConfigureAwait(false))
            .ToHashSet();
        return [.. links.Where(r => !archived.Contains(r.ReferenceTypeId))
            .Where(r => live.Add(new { r.SourceNodeId, r.TargetNodeId, r.ReferenceTypeId }))];

        bool EndedByAgent(Guid nodeId, DateTime endedAt) => deletes.TryGetValue(nodeId, out var times) && times.Contains(endedAt);
        bool Live(Guid nodeId) => plan.Planned.TryGetValue(nodeId, out var p) && p.Live;
    }

    /// <summary>
    /// Plans the document part: for each document an agent saved since <paramref name="since"/>, the text it had just before the agent's
    /// first save (null: empty). Documents of agent-made items the unwind keeps for a person (<paramref name="keptMade"/>) are left alone.
    /// </summary>
    private async Task<List<(DocumentRevision Current, DocumentRevision? Target)>> PlanDocumentsAsync(
        ReunionDbContext db, Guid universeId, DateTime since, HashSet<Guid> keptMade, List<UnwindSkip> skipped, CancellationToken ct)
    {
        var recent = await db.DocumentRevisions.AsNoTracking().Where(r => r.UniverseId == universeId && r.ValidFrom >= since)
            .Select(r => new { r.Id, r.NodeId, r.AgentTokenId, r.IsAgentUndo, r.ValidTo, r.ValidFrom }).ToListAsync(ct).ConfigureAwait(false);
        var candidates = recent.GroupBy(r => r.NodeId).Where(g => g.Any(r => r.AgentTokenId is not null) && !keptMade.Contains(g.Key)).ToList();
        var writes = new List<(DocumentRevision, DocumentRevision?)>();
        if (candidates.Count == 0)
        {
            return writes;
        }

        var ids = candidates.Select(g => g.Key).ToList();
        var revisions = (await IdChunks.LoadAsync(ids, chunk => db.DocumentRevisions.AsNoTracking()
                .Where(r => chunk.Contains(r.NodeId) && (r.ValidTo == null || r.ValidTo >= since)).ToListAsync(ct)).ConfigureAwait(false))
            .ToLookup(r => r.NodeId);
        var names = (await IdChunks.LoadAsync(ids, chunk => db.NodeRevisions.AsNoTracking().Current().Where(r => chunk.Contains(r.NodeId))
                .Select(r => new { r.NodeId, r.Name }).ToListAsync(ct)).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId, r => r.Name);

        foreach (var group in candidates)
        {
            var current = revisions[group.Key].SingleOrDefault(r => r.ValidTo is null);
            if (current is null)
            {
                continue; // gone
            }

            var first = group.Where(r => r.AgentTokenId is not null).Min(r => r.ValidFrom);
            if (group.Any(r => r.AgentTokenId is null && !r.IsAgentUndo && r.ValidFrom > first))
            {
                skipped.Add(new UnwindSkip(group.Key, Unprotect(universeId, names.GetValueOrDefault(group.Key, "")), true, UnwindSkipReason.ChangedByAPerson));
                continue;
            }

            var target = Before(revisions[group.Key], first);
            var same = target is null
                ? Unprotect(universeId, current.ContentHtml).Length == 0
                : current.Id == target.Id || SameText(universeId, current.ContentHtml, target.ContentHtml);
            if (!same)
            {
                writes.Add((current, target)); // an earlier unwind may have put it back already
            }
        }

        return writes;
    }

    /// <summary>
    /// Deletes agents' revisions from <paramref name="since"/> on, for good (W-14.7): the universe's owner only, on the server. Items a person
    /// changed after the agent are skipped, because their change builds on the agent's text. Recorded in <c>AgentPurges</c> (counts, no content).
    /// A protected universe (F-05) is refused unless <paramref name="protectionUnlocked"/>, as for <see cref="UnwindAsync"/>.
    /// </summary>
    public async Task<PurgeResult> PurgeAsync(Guid universeId, DateTime since, bool protectionUnlocked = false, CancellationToken ct = default)
    {
        UtcTime.EnsureUtc(since);
        RequirePerson();
        await EnsureAsync(universeId, UniverseRole.Owner, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, universeId, ct).ConfigureAwait(false);
        await EnsureUnlockedAsync(db, universeId, protectionUnlocked, ct).ConfigureAwait(false);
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

    /// <summary>
    /// A protected universe (F-05) is changed here only when the caller says it is unlocked: the release channel and the session's unlock
    /// live in the UI (<c>UniverseModel.CanWrite</c>), so the service reads the same setting the agent tools do and trusts the caller for the rest.
    /// </summary>
    private static async Task EnsureUnlockedAsync(ReunionDbContext db, Guid universeId, bool protectionUnlocked, CancellationToken ct)
    {
        if (protectionUnlocked)
        {
            return;
        }

        var value = await db.UniverseSettings.AsNoTracking().Current()
            .Where(s => s.UniverseId == universeId && s.Key == UniverseSettingKeys.IsProtected).Select(s => s.Value)
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);
        if (value == "true")
        {
            throw new DataException(DataErrorCode.Invalid, "This universe is protected. Unlock it for this session before undoing agents' changes.");
        }
    }
}
