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

    /// <summary>Removing it (or putting it back as deleted) would leave a link a person made pointing at nothing.</summary>
    LinkedByAPerson = 3,
}

/// <summary>
/// Something an unwind didn't touch, for the person to review (W-14.7): an item, its document, a version label on it, or (with
/// <paramref name="LinkedName"/>) a link from it to another item.
/// </summary>
public sealed record UnwindSkip(Guid NodeId, string Name, bool IsDocument, UnwindSkipReason Reason, string? LinkedName = null, bool IsLabel = false);

/// <summary>What an unwind did (or, as a preview, would do).</summary>
public sealed record UnwindResult(
    int ItemsRestored, int ItemsRemoved, int DocumentsRestored, IReadOnlyList<UnwindSkip> Skipped, bool IsPreview,
    int LinksRestored = 0, int LabelsRestored = 0);

/// <summary>What a purge removed (W-14.7).</summary>
public sealed record PurgeResult(int NodeRevisions, int DocumentRevisions, int Nodes, int Skipped, int Links = 0, int Labels = 0);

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
        var links = scope == UnwindScope.Everything ? await PlanLinksAsync(db, universeId, since, plan, skipped, ct).ConfigureAwait(false) : [];
        var labels = scope == UnwindScope.Everything ? await PlanLabelsAsync(db, universeId, since, skipped, ct).ConfigureAwait(false) : [];
        var result = new UnwindResult(
            plan.Writes.Count - plan.Removed, plan.Removed, documentWrites.Count, skipped, preview, links.Count, labels.Count);
        if (preview || (plan.Writes.Count == 0 && documentWrites.Count == 0 && links.Count == 0 && labels.Count == 0))
        {
            return result;
        }

        var now = WriteTime(plan.Writes.Select(w => w.Current.ValidFrom)
            .Concat(documentWrites.Select(w => w.Current.ValidFrom))
            .Concat(links.SelectMany(w => new[] { w.Current?.ValidFrom, w.Target?.ValidTo }.OfType<DateTime>()))
            .Concat(labels.SelectMany(w => new[] { w.Current?.ValidFrom, w.Target?.ValidTo }.OfType<DateTime>())));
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

        // Links and labels (W-14.7): what the agent started ends, and what it ended starts a new lifetime (A.1: re-adding inserts a row).
        var userId = UserId;
        foreach (var (current, target) in links)
        {
            if (current is not null)
            {
                var closed = await db.NodeReferences.Where(r => r.Id == current.Id && r.ValidTo == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(r => r.ValidTo, now).SetProperty(r => r.EndedBy, userId).SetProperty(r => r.IsEndedByAgentUndo, true), ct)
                    .ConfigureAwait(false);
                if (closed != 1)
                {
                    throw Conflict();
                }
            }

            if (target is not null)
            {
                db.NodeReferences.Add(new NodeReference
                {
                    Id = NewId(),
                    UniverseId = universeId,
                    SourceNodeId = target.SourceNodeId,
                    TargetNodeId = target.TargetNodeId,
                    ReferenceTypeId = target.ReferenceTypeId,
                    StartText = target.StartText, // stored values copied as they are, like a revision's copy (A.13)
                    EndText = target.EndText,
                    ValidFrom = now,
                    CreatedBy = userId,
                    IsAgentUndo = true,
                });
            }
        }

        foreach (var (current, target) in labels)
        {
            if (current is not null)
            {
                var closed = await db.DocumentVersionTags.Where(t => t.Id == current.Id && t.ValidTo == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(t => t.ValidTo, now).SetProperty(t => t.IsEndedByAgentUndo, true), ct).ConfigureAwait(false);
                if (closed != 1)
                {
                    throw Conflict();
                }
            }

            if (target is not null)
            {
                db.DocumentVersionTags.Add(new DocumentVersionTag
                {
                    Id = NewId(),
                    DocumentRevisionId = target.DocumentRevisionId,
                    UniverseId = universeId,
                    Text = target.Text,
                    ValidFrom = now,
                    EditedBy = userId,
                    IsAgentUndo = true,
                });
            }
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
        Dictionary<Guid, (Guid? Parent, bool Live)> Planned)
    {
        public static NodePlan Empty { get; } = new([], 0, [], []);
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
        }

        // An item the unwind would delete stays if a person's link to it would still be there: any such link for an item the agent made,
        // and one added since the agent brought an item back.
        if (removals.Count > 0 || restores.Values.Any(r => r.Target.IsDeleted))
        {
            var links = await PersonLinksAsync(db, universeId, since, tree, ct).ConfigureAwait(false);
            foreach (var id in removals.Keys.Where(id => links[id].Any()).ToList())
            {
                removals.Remove(id);
                keptMade.Add(id);
                Drop(id, UnwindSkipReason.LinkedByAPerson);
            }

            foreach (var (id, (current, target)) in restores.ToList())
            {
                var first = candidates.Single(g => g.Key == id).Where(r => r.AgentTokenId is not null).Min(r => r.ValidFrom);
                if (target.IsDeleted && !current.IsDeleted && links[id].Any(at => at > first))
                {
                    restores.Remove(id);
                    Drop(id, UnwindSkipReason.LinkedByAPerson);
                }
            }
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

        return new NodePlan(writes, removals.Count, keptMade, planned);
    }

    /// <summary>
    /// For each item, when each of a person's links to or from it that the unwind would leave in place (or put back) was written. Only
    /// links whose other end is an item that exists now.
    /// </summary>
    private static async Task<ILookup<Guid, DateTime>> PersonLinksAsync(
        ReunionDbContext db, Guid universeId, DateTime since, Dictionary<Guid, (Guid? Parent, bool Live)> tree, CancellationToken ct)
    {
        var rows = await db.NodeReferences.AsNoTracking().Where(r => r.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var after = Chains(rows).Select(chain =>
        {
            if (!chain.Any(r => AgentChangedSince(r, since)))
            {
                return chain.SingleOrDefault(r => r.ValidTo is null);
            }

            var (current, target, byPerson) = Compare(chain, since);
            return byPerson ? current : target;
        });
        bool Exists(Guid id) => tree.TryGetValue(id, out var n) && n.Live;
        return after.OfType<NodeReference>().Where(r => r.AgentTokenId is null)
            .SelectMany(r => new[] { (End: r.SourceNodeId, Other: r.TargetNodeId, r.ValidFrom), (End: r.TargetNodeId, Other: r.SourceNodeId, r.ValidFrom) })
            .Where(l => Exists(l.Other))
            .ToLookup(l => l.End, l => l.ValidFrom);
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
    /// Plans the link part. A link's history is a chain of rows: a change of dates closes one and opens the next, and an unwind's row
    /// continues the chain it restores. For each chain an agent started or ended a row of since <paramref name="since"/>, the row that was
    /// live just before the agent's first such change is what should be live again; a person's change after that keeps the chain as it is
    /// (W-14.7). A link only comes back when both its items will be live, its type isn't archived and no live link already says the same.
    /// </summary>
    private async Task<List<(NodeReference? Current, NodeReference? Target)>> PlanLinksAsync(
        ReunionDbContext db, Guid universeId, DateTime since, NodePlan plan, List<UnwindSkip> skipped, CancellationToken ct)
    {
        var writes = new List<(NodeReference? Current, NodeReference? Target)>();
        var rows = await db.NodeReferences.AsNoTracking().Where(r => r.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        var candidates = Chains(rows).Where(c => c.Any(r => AgentChangedSince(r, since))).ToList();
        if (candidates.Count == 0)
        {
            return writes;
        }

        var nodes = (await db.NodeRevisions.AsNoTracking().Current().Where(r => r.UniverseId == universeId)
                .Select(r => new { r.NodeId, r.Name, r.IsDeleted }).ToListAsync(ct).ConfigureAwait(false))
            .ToDictionary(r => r.NodeId, r => (r.Name, Live: !r.IsDeleted));
        bool Live(Guid id) => plan.Planned.TryGetValue(id, out var p) ? p.Live : nodes.TryGetValue(id, out var n) && n.Live;
        string Name(Guid id) => nodes.TryGetValue(id, out var n) ? Unprotect(universeId, n.Name) : "";

        var types = await db.ReferenceTypes.AsNoTracking().Where(t => t.UniverseId == universeId).ToDictionaryAsync(t => t.Id, ct).ConfigureAwait(false);
        foreach (var chain in candidates)
        {
            var (current, target, byPerson) = Compare(chain, since);
            if (current is null ? target is null : target is not null
                && UnprotectDate(universeId, current.StartText) == UnprotectDate(universeId, target.StartText)
                && UnprotectDate(universeId, current.EndText) == UnprotectDate(universeId, target.EndText))
            {
                continue; // as it was: an earlier unwind, or the agent undid itself
            }

            var any = chain[0];
            if (byPerson)
            {
                skipped.Add(new UnwindSkip(any.SourceNodeId, Name(any.SourceNodeId), false, UnwindSkipReason.ChangedByAPerson, Name(any.TargetNodeId)));
                continue;
            }

            if (target is not null && (!Live(target.SourceNodeId) || !Live(target.TargetNodeId)
                || !types.TryGetValue(target.ReferenceTypeId, out var type) || type.IsArchived))
            {
                continue;
            }

            writes.Add((current, target));
        }

        // Drop restores another live link (one that stays, or one restored just before) already covers.
        var ending = writes.Where(w => w.Current is not null).Select(w => w.Current!.Id).ToHashSet();
        var live = rows.Where(r => r.ValidTo is null && !ending.Contains(r.Id)).ToList();
        for (var i = 0; i < writes.Count; i++)
        {
            if (writes[i].Target is not { } target)
            {
                continue;
            }

            var timed = types[target.ReferenceTypeId].IsTimed;
            var start = UnprotectDate(universeId, target.StartText);
            if (live.Any(r => r.SourceNodeId == target.SourceNodeId && r.TargetNodeId == target.TargetNodeId && r.ReferenceTypeId == target.ReferenceTypeId
                && (!timed || UnprotectDate(universeId, r.StartText) == start)))
            {
                writes[i] = (writes[i].Current, null);
            }
            else
            {
                live.Add(target);
            }
        }

        writes.RemoveAll(w => w.Current is null && w.Target is null);
        return writes;
    }

    private static List<List<NodeReference>> Chains(List<NodeReference> rows)
    {
        var chains = new List<List<NodeReference>>();
        foreach (var key in rows.OrderBy(r => r.ValidFrom).ThenBy(r => r.Id).GroupBy(r => (r.SourceNodeId, r.TargetNodeId, r.ReferenceTypeId)))
        {
            var own = new List<List<NodeReference>>();
            foreach (var row in key)
            {
                var chain = own.FirstOrDefault(c => c[^1].ValidTo == row.ValidFrom)
                    ?? (row.IsAgentUndo
                        ? own.FirstOrDefault(c => c[^1].ValidTo <= row.ValidFrom && c.Any(r => r.StartText == row.StartText && r.EndText == row.EndText))
                        : null);
                if (chain is null)
                {
                    own.Add([row]);
                }
                else
                {
                    chain.Add(row);
                }
            }

            chains.AddRange(own);
        }

        return chains;
    }

    /// <summary>
    /// Plans the version label part: for each document revision whose label an agent set or removed since <paramref name="since"/>, the
    /// label it had just before the agent's first change, unless a person changed it after that.
    /// </summary>
    private async Task<List<(DocumentVersionTag? Current, DocumentVersionTag? Target)>> PlanLabelsAsync(
        ReunionDbContext db, Guid universeId, DateTime since, List<UnwindSkip> skipped, CancellationToken ct)
    {
        var writes = new List<(DocumentVersionTag?, DocumentVersionTag?)>();
        var rows = await db.DocumentVersionTags.AsNoTracking().Where(t => t.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var revision in rows.GroupBy(t => t.DocumentRevisionId).Where(g => g.Any(t => AgentChangedSince(t, since))))
        {
            var (current, target, byPerson) = Compare([.. revision.OrderBy(t => t.ValidFrom)], since);
            if (current is null ? target is null : target is not null && SameText(universeId, current.Text, target.Text))
            {
                continue;
            }

            if (!byPerson)
            {
                writes.Add((current, target));
                continue;
            }

            var owner = await (
                from d in db.DocumentRevisions
                join n in db.NodeRevisions.Current() on d.NodeId equals n.NodeId
                where d.Id == revision.Key
                select new { d.NodeId, n.Name }).SingleAsync(ct).ConfigureAwait(false);
            skipped.Add(new UnwindSkip(owner.NodeId, Unprotect(universeId, owner.Name), false, UnwindSkipReason.ChangedByAPerson, IsLabel: true));
        }

        return writes;
    }

    private static bool AgentChangedSince(IAgentLifetime row, DateTime since) =>
        (row.AgentTokenId is not null && row.ValidFrom >= since) || (row.EndedByAgentTokenId is not null && row.ValidTo >= since);

    /// <summary>
    /// A chain's row now, its row just before the agent's first change since <paramref name="since"/>, and whether a person started or
    /// ended one of its rows after that change. What an unwind wrote or ended is neither an agent's change nor a person's.
    /// </summary>
    private static (T? Current, T? Target, bool ByPerson) Compare<T>(List<T> chain, DateTime since)
        where T : class, IAgentLifetime
    {
        var first = chain.SelectMany(r => new[]
            {
                r.AgentTokenId is not null && r.ValidFrom >= since ? r.ValidFrom : (DateTime?)null,
                r.EndedByAgentTokenId is not null && r.ValidTo >= since ? r.ValidTo : null,
            })
            .Min()!.Value;
        var byPerson = chain.Any(r => (r.AgentTokenId is null && !r.IsAgentUndo && r.ValidFrom > first)
            || (r.ValidTo > first && r.EndedByAgentTokenId is null && !r.IsEndedByAgentUndo));
        return (chain.SingleOrDefault(r => r.ValidTo is null), Before(chain, first), byPerson);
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
            LinkCount = counts.Links,
            LabelCount = counts.Labels,
            SkippedCount = counts.Skipped,
        });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return new PurgeResult(counts.NodeRevisions, counts.DocumentRevisions, counts.Nodes, counts.Skipped, counts.Links, counts.Labels);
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
