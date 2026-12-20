using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Node write rules (A.4): create, edit metadata, move / reorder, delete, undelete.</summary>
public sealed class NodeService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>The longest name a node can be given. Imported names aren't held to it.</summary>
    public const int MaxNameLength = 200;

    private static void CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength)
        {
            throw new DataException(DataErrorCode.Invalid, $"A name is 1 to {MaxNameLength} characters.");
        }
    }

    /// <summary>
    /// Creates a node of <paramref name="nodeTypeId"/> under <paramref name="parentNodeId"/>
    /// (A.4 "Create node"), with its empty document if the type has one, and any auto-created
    /// children (e.g. a Scene's Story Text).
    /// </summary>
    public Task<NodeSnapshot> CreateAsync(
        Guid parentNodeId, Guid nodeTypeId, string? name = null, NodePosition position = default, CancellationToken ct = default) =>
        CreateAsync(parentNodeId, nodeTypeId, name, position, new NodeDetails(), ct);

    /// <summary>
    /// As the other <see cref="CreateAsync(Guid, Guid, string?, NodePosition, CancellationToken)"/>, with a description and dates, all in
    /// one write: dates the type doesn't allow are refused before anything is created.
    /// </summary>
    public async Task<NodeSnapshot> CreateAsync(
        Guid parentNodeId, Guid nodeTypeId, string? name, NodePosition position, NodeDetails details, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(details);
        if (name is not null) // null takes the type's default name
        {
            CheckName(name);
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var parent = await FindNodeAsync(db, parentNodeId, ct).ConfigureAwait(false);
        await EnsureAsync(parent.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, parent.UniverseId, ct).ConfigureAwait(false);
        parent = await FindNodeAsync(db, parentNodeId, ct).ConfigureAwait(false); // its type can change (ChangeTypeAsync): read it after waiting
        var parentRevision = await CurrentRevisionAsync(db, parentNodeId, ct).ConfigureAwait(false);
        if (parentRevision.IsDeleted)
        {
            throw new DataException(DataErrorCode.Deleted, "Can't add to a deleted node.");
        }

        var rules = await UniverseRules.LoadAsync(db, parent.UniverseId, ct).ConfigureAwait(false);
        var type = rules.Type(nodeTypeId);
        if (type.IsArchived)
        {
            throw new DataException(DataErrorCode.Invalid, $"The node type {type.Name} is archived.");
        }

        var rule = rules.RequireRule(parent.NodeTypeId, type.Id);
        var startText = details.Start.Trim();
        var endText = details.End.Trim();
        if (startText.Length > 0 || endText.Length > 0)
        {
            CheckPeriod(type, startText, endText);
        }

        var siblings = await TreeQuery.LiveChildrenAsync(db, parentNodeId, ct).ConfigureAwait(false);
        EnsureRoomFor(rule, type, siblings);

        var placement = TreeQuery.Place(siblings, position);
        var rekeyed = await LoadRekeyedAsync(db, placement, ct).ConfigureAwait(false);
        var now = WriteTime(rekeyed.Select(r => r.ValidFrom));
        await RekeyAsync(db, rekeyed, placement, now, ct).ConfigureAwait(false);
        var revision = AddNodeTree(db, rules, parent.UniverseId, parentNodeId, type, name ?? type.DefaultNewName, placement.Sort, now, details.Description);
        revision.StartText = ProtectDate(parent.UniverseId, startText);
        revision.EndText = ProtectDate(parent.UniverseId, endText);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(revision, type.Id);
    }

    /// <summary>
    /// Changes a node's name, description and tag (A.4 "Edit metadata"). <paramref name="expectedRevisionId"/>
    /// is the revision the user edited; if it's no longer current, this fails with <see cref="DataErrorCode.Conflict"/>.
    /// </summary>
    /// <remarks>The universe's root can't be edited here: its name is the universe's name, renamed by <see cref="UniverseService.RenameAsync"/> (Q-14).</remarks>
    public Task<NodeSnapshot> EditAsync(Guid expectedRevisionId, NodeEdit edit, CancellationToken ct = default) =>
        ReviseAsync(expectedRevisionId, edit, universeIdOfRoot: null, ct);

    /// <summary>
    /// Writes a new metadata revision. With <paramref name="universeIdOfRoot"/> null, the revision must
    /// be a normal node's (Editor role); otherwise it must be that universe's root (Manager role, Q-14).
    /// </summary>
    internal async Task<NodeSnapshot> ReviseAsync(Guid expectedRevisionId, NodeEdit edit, Guid? universeIdOfRoot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(edit);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var current = await ExpectedRevisionAsync(
            db, expectedRevisionId, universeIdOfRoot is null ? UniverseRole.Editor : UniverseRole.Manager, universeIdOfRoot, ct).ConfigureAwait(false);
        var isRoot = current.ParentNodeId is null;
        if (universeIdOfRoot is { } universeId)
        {
            if (!isRoot || current.UniverseId != universeId)
            {
                throw new DataException(DataErrorCode.Invalid, "That revision isn't this universe's root.");
            }
        }
        else
        {
            if (isRoot)
            {
                throw new DataException(DataErrorCode.Invalid, "The universe is renamed from its settings page, not edited as a node.");
            }
        }

        var node = await FindNodeAsync(db, current.NodeId, ct).ConfigureAwait(false);

        // Only a new name is checked, so a node with an imported name outside the rules can still be tagged, dated and described.
        if (edit.Name != Unprotect(current.UniverseId, current.Name))
        {
            CheckName(edit.Name);
        }

        var (startText, endText) = await CheckDatesAsync(db, node, current, edit, ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var now = WriteTime(current.ValidFrom);
        await CloseAsync(db.NodeRevisions, current.Id, now, ct).ConfigureAwait(false);
        var next = current.CopyAsNext(NewId(), now, UserId);
        next.StartText = ProtectDate(current.UniverseId, startText);
        next.EndText = ProtectDate(current.UniverseId, endText);
        next.Name = Protect(current.UniverseId, edit.Name);
        next.Description = Protect(current.UniverseId, edit.Description);
        next.TagShape = (int)edit.Tag.Shape;
        next.TagFill = edit.Tag.Fill;
        next.TagStroke = edit.Tag.Stroke;
        next.TagBackground = edit.Tag.Background;
        db.NodeRevisions.Add(next);
        // Only a change of name or description is a new searchable version: a tag or colour edit repeats the text (A.8).
        if (edit.Name != Unprotect(current.UniverseId, current.Name) || edit.Description != Unprotect(current.UniverseId, current.Description))
        {
            QueueSearch(db, next, edit.Name, edit.Description);
        }

        await SaveAsync(db, ct).ConfigureAwait(false);
        await FlushSearchAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(next, node.NodeTypeId);
    }

    /// <summary>
    /// The dates a node's revision will carry. An edit that names none (null) keeps what the node has, even hidden ones
    /// (<see cref="NodeDateMode"/>). Naming a date needs a type with dates; each must be a valid <see cref="PartialDate"/>,
    /// a point has no end, an end needs a start, and the start can't be after the end.
    /// </summary>
    private async Task<(string Start, string End)> CheckDatesAsync(ReunionDbContext db, Node node, NodeRevision current, NodeEdit edit, CancellationToken ct)
    {
        var start = edit.Start?.Trim() ?? UnprotectDate(current.UniverseId, current.StartText);
        var end = edit.End?.Trim() ?? UnprotectDate(current.UniverseId, current.EndText);
        var changed = (edit.Start is not null && start != UnprotectDate(current.UniverseId, current.StartText))
            || (edit.End is not null && end != UnprotectDate(current.UniverseId, current.EndText));
        if (!changed)
        {
            return (start, end);
        }

        var type = await db.NodeTypes.AsNoTracking().SingleAsync(t => t.Id == node.NodeTypeId, ct).ConfigureAwait(false);
        // A single date names no end; a hidden one left from when the type had periods stays as it is, and isn't checked.
        CheckPeriod(type, start, type.DateMode == NodeDateMode.Point && edit.End is null ? "" : end);
        return (start, end);
    }

    /// <summary>Refuses dates a node of <paramref name="type"/> can't carry (see <see cref="CheckDatesAsync"/>).</summary>
    private static void CheckPeriod(NodeType type, string start, string end)
    {
        if (type.DateMode == NodeDateMode.None)
        {
            throw new DataException(DataErrorCode.Invalid, $"{type.PluralName} don't have dates.");
        }

        if (!PartialDate.IsValid(start) || !PartialDate.IsValid(end))
        {
            throw new DataException(DataErrorCode.Invalid, "Dates are written as a year (1955), a month (1955-06) or a day (1955-06-12), with an optional time.");
        }

        if (end.Length > 0 && (type.DateMode == NodeDateMode.Point || start.Length == 0))
        {
            throw new DataException(DataErrorCode.Invalid, type.DateMode == NodeDateMode.Point ? $"A {type.Name} has one date, no end." : "A period needs a start before it has an end.");
        }

        if (PartialDate.IsAfter(start, end))
        {
            throw new DataException(DataErrorCode.Invalid, "A period can't start after it ends.");
        }
    }

    /// <summary>
    /// Moves a node under <paramref name="newParentNodeId"/> (which may be its current parent, to
    /// reorder) at <paramref name="position"/> (A.4 "Move / reorder"). Usually only the moved node gets a
    /// new revision (R-16); when the place falls inside a group of equal sort keys, the tied siblings get new
    /// revisions with fresh keys too, at the same time and by the same user (A.6). Checks the child rules and
    /// refuses cycles.
    /// </summary>
    public async Task<NodeSnapshot> MoveAsync(
        Guid expectedRevisionId, Guid newParentNodeId, NodePosition position = default, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var current = await ExpectedRevisionAsync(db, expectedRevisionId, UniverseRole.Editor, universeId: null, ct).ConfigureAwait(false);
        if (current.ParentNodeId is not { } oldParentId)
        {
            throw new DataException(DataErrorCode.Invalid, "The universe itself can't be moved.");
        }

        var node = await FindNodeAsync(db, current.NodeId, ct).ConfigureAwait(false);
        var newParent = await FindNodeAsync(db, newParentNodeId, ct).ConfigureAwait(false);
        if (newParent.UniverseId != node.UniverseId)
        {
            throw new DataException(DataErrorCode.Invalid, "Nodes can't move to another universe.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        node = await FindNodeAsync(db, node.Id, ct).ConfigureAwait(false); // types can change (ChangeTypeAsync): read them after waiting
        newParent = await FindNodeAsync(db, newParentNodeId, ct).ConfigureAwait(false);
        if ((await CurrentRevisionAsync(db, newParentNodeId, ct).ConfigureAwait(false)).IsDeleted)
        {
            throw new DataException(DataErrorCode.Deleted, "Can't move into a deleted node.");
        }

        var rules = await UniverseRules.LoadAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        var type = rules.Type(node.NodeTypeId);

        // Putting a node in another place needs a live rule. Reordering where it already is does not: a rule an administrator
        // archived since stops new placements, but doesn't make the nodes already there impossible to arrange.
        var rule = oldParentId == newParentNodeId
            ? rules.Rule(newParent.NodeTypeId, type.Id) ?? new NodeTypeChildRule { UniverseId = node.UniverseId, ParentNodeTypeId = newParent.NodeTypeId, ChildNodeTypeId = type.Id }
            : rules.RequireRule(newParent.NodeTypeId, type.Id);
        await EnsureNotAncestorAsync(db, node.Id, newParentNodeId, ct).ConfigureAwait(false);

        var siblings = await TreeQuery.LiveChildrenAsync(db, newParentNodeId, ct).ConfigureAwait(false);
        siblings.RemoveAll(s => s.NodeId == node.Id);
        if (oldParentId != newParentNodeId)
        {
            EnsureRoomFor(rule, type, siblings);
            await EnsureMinimumKeptAsync(db, rules, oldParentId, type, ct).ConfigureAwait(false);
        }

        var placement = TreeQuery.Place(siblings, position);
        var rekeyed = await LoadRekeyedAsync(db, placement, ct).ConfigureAwait(false);
        var now = WriteTime(rekeyed.Select(r => r.ValidFrom).Append(current.ValidFrom));
        await CloseAsync(db.NodeRevisions, current.Id, now, ct).ConfigureAwait(false);
        await RekeyAsync(db, rekeyed, placement, now, ct).ConfigureAwait(false);
        var next = current.CopyAsNext(NewId(), now, UserId);
        next.ParentNodeId = newParentNodeId;
        next.Sort = placement.Sort;
        db.NodeRevisions.Add(next);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(next, node.NodeTypeId);
    }

    /// <summary>
    /// Changes a node's type (A.4 "Change type"), for restructuring a universe: events moved to a new "timeline" type, say. The node keeps
    /// its ID, documents, history and links. The new type must be live, allowed under the node's parent (with room), allowed to hold every
    /// child the node has (within each rule's maximum, and with each rule's minimum already met), have a document exactly when the old one
    /// did, and keep every live link allowed by the link type's rules. Only the node's type changes: the type is on the node itself, not on
    /// a revision, so older views of the node show the new type too. A new revision (same name, text and place) marks when it happened.
    /// </summary>
    /// <param name="expectedRevisionId">The revision the user was looking at; if it is no longer current this fails with a conflict.</param>
    /// <param name="newNodeTypeId">The type it becomes.</param>
    /// <param name="ct">Cancellation.</param>
    /// <param name="newParentNodeId">
    /// Moves the node under another parent (at the end) in the same step. When an administrator removed a type together with the type it
    /// sat under, neither a type change nor a move alone is allowed, because each would leave the node in a place no live rule allows.
    /// </param>
    public async Task<NodeSnapshot> ChangeTypeAsync(Guid expectedRevisionId, Guid newNodeTypeId, Guid? newParentNodeId = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var current = await ExpectedRevisionAsync(db, expectedRevisionId, UniverseRole.Editor, universeId: null, ct).ConfigureAwait(false);
        if (current.ParentNodeId is not { } oldParentId)
        {
            throw new DataException(DataErrorCode.Invalid, "The universe itself has no type to change.");
        }

        var node = await FindNodeAsync(db, current.NodeId, ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        node = await FindNodeAsync(db, node.Id, ct).ConfigureAwait(false);
        var rules = await UniverseRules.LoadAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        var oldType = rules.Type(node.NodeTypeId);
        var newType = rules.Type(newNodeTypeId);
        if (newType.Id == oldType.Id)
        {
            throw new DataException(DataErrorCode.Invalid, $"It is already a {oldType.Name}.");
        }

        if (newType.IsArchived)
        {
            throw new DataException(DataErrorCode.Invalid, $"The node type {newType.Name} is archived.");
        }

        if (newType.HasDocument != oldType.HasDocument)
        {
            throw new DataException(DataErrorCode.Invalid, $"A {oldType.Name} can't become a {newType.Name}: only one of them has a document.");
        }

        var parentId = newParentNodeId ?? oldParentId;
        var moving = parentId != oldParentId;
        var parent = await FindNodeAsync(db, parentId, ct).ConfigureAwait(false);
        if (parent.UniverseId != node.UniverseId)
        {
            throw new DataException(DataErrorCode.Invalid, "Nodes can't move to another universe.");
        }

        if (moving)
        {
            if ((await CurrentRevisionAsync(db, parentId, ct).ConfigureAwait(false)).IsDeleted)
            {
                throw new DataException(DataErrorCode.Deleted, "Can't move into a deleted node.");
            }

            await EnsureNotAncestorAsync(db, node.Id, parentId, ct).ConfigureAwait(false);
        }

        var rule = rules.RequireRule(parent.NodeTypeId, newType.Id);
        var siblings = await TreeQuery.LiveChildrenAsync(db, parentId, ct).ConfigureAwait(false);
        siblings.RemoveAll(s => s.NodeId == node.Id);
        EnsureRoomFor(rule, newType, siblings);
        await EnsureMinimumKeptAsync(db, rules, oldParentId, oldType, ct).ConfigureAwait(false);

        // What it holds must fit the new type: each child allowed, no more of a kind than the rule's maximum, and the minimums already met.
        var children = await TreeQuery.LiveChildrenAsync(db, node.Id, ct).ConfigureAwait(false);
        foreach (var kind in children.GroupBy(c => c.NodeTypeId))
        {
            var childRule = rules.RequireRule(newType.Id, kind.Key);
            if (childRule.MaxChildren is { } max && kind.Count() > max)
            {
                var childType = rules.Type(kind.Key);
                throw new DataException(DataErrorCode.TooManyChildren,
                    $"A {newType.Name} can have at most {max} {(max == 1 ? childType.Name : childType.PluralName)}, and this has {kind.Count()}.");
            }
        }

        foreach (var childRule in rules.RulesOf(newType.Id).Where(r => r.MinChildren > 0))
        {
            if (children.Count(c => c.NodeTypeId == childRule.ChildNodeTypeId) < childRule.MinChildren)
            {
                var childType = rules.Type(childRule.ChildNodeTypeId);
                throw new DataException(DataErrorCode.TooFewChildren,
                    $"A {newType.Name} needs at least {childRule.MinChildren} {(childRule.MinChildren == 1 ? childType.Name : childType.PluralName)}, and this has none of them to give.");
            }
        }

        await EnsureLinksStillAllowedAsync(db, node, oldType, newType, ct).ConfigureAwait(false);

        TreeQuery.Placement? placement = null;
        List<NodeRevision> rekeyed = [];
        if (moving)
        {
            placement = TreeQuery.Place(siblings, default);
            rekeyed = await LoadRekeyedAsync(db, placement, ct).ConfigureAwait(false);
        }

        var now = WriteTime(rekeyed.Select(r => r.ValidFrom).Append(current.ValidFrom));
        await CloseAsync(db.NodeRevisions, current.Id, now, ct).ConfigureAwait(false);
        if (placement is { } place)
        {
            await RekeyAsync(db, rekeyed, place, now, ct).ConfigureAwait(false);
        }

        var next = current.CopyAsNext(NewId(), now, UserId);
        if (placement is { } placed)
        {
            next.ParentNodeId = parentId;
            next.Sort = placed.Sort;
        }

        db.NodeRevisions.Add(next);
        var newId = newType.Id;
        await db.Nodes.Where(n => n.Id == node.Id).ExecuteUpdateAsync(s => s.SetProperty(n => n.NodeTypeId, newId), ct).ConfigureAwait(false);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(next, newType.Id);
    }

    /// <summary>Refuses a type change after which a live link of the node would match no live rule of its reference type.</summary>
    private static async Task EnsureLinksStillAllowedAsync(ReunionDbContext db, Node node, NodeType oldType, NodeType newType, CancellationToken ct)
    {
        var links = await db.NodeReferences.AsNoTracking().Current()
            .Where(r => r.SourceNodeId == node.Id || r.TargetNodeId == node.Id)
            .Select(r => new { r.SourceNodeId, r.TargetNodeId, r.ReferenceTypeId })
            .ToListAsync(ct).ConfigureAwait(false);
        if (links.Count == 0)
        {
            return;
        }

        var typeIds = links.Select(l => l.ReferenceTypeId).Distinct().ToList();
        var referenceRules = await db.ReferenceTypeRules.AsNoTracking().Where(r => typeIds.Contains(r.ReferenceTypeId) && !r.IsArchived).ToListAsync(ct).ConfigureAwait(false);
        var referenceTypes = await db.ReferenceTypes.AsNoTracking().Where(t => typeIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct).ConfigureAwait(false);
        var otherIds = links.Select(l => l.SourceNodeId == node.Id ? l.TargetNodeId : l.SourceNodeId).Distinct().ToList();
        var others = await IdChunks.LoadAsync(otherIds, chunk =>
            db.Nodes.AsNoTracking().Where(n => chunk.Contains(n.Id)).Select(n => new { n.Id, n.NodeTypeId }).ToListAsync(ct)).ConfigureAwait(false);
        var otherTypes = others.ToDictionary(o => o.Id, o => o.NodeTypeId);

        foreach (var link in links)
        {
            var referenceType = referenceTypes[link.ReferenceTypeId];
            if (referenceType.IsArchived)
            {
                continue; // a removed link type allows nothing new, and its links don't stop a node changing type
            }

            var sourceType = link.SourceNodeId == node.Id ? newType.Id : otherTypes[link.SourceNodeId];
            var targetType = link.TargetNodeId == node.Id ? newType.Id : otherTypes[link.TargetNodeId];
            var rulesOfType = referenceRules.Where(r => r.ReferenceTypeId == link.ReferenceTypeId).ToList();
            if (!ReferenceService.PairAllowed(rulesOfType, referenceType, sourceType, targetType))
            {
                throw new DataException(
                    DataErrorCode.Invalid,
                    $"A {oldType.Name} can't become a {newType.Name} while it has a \"{referenceType.Name}\" link that a {newType.Name} isn't allowed to have. Remove the link first.");
            }
        }
    }

    /// <summary>
    /// Deletes a node and every live descendant (A.4 "Delete node"): each gets a tombstone
    /// revision at the same timestamp, and every live reference to or from them is closed.
    /// Document revisions stay, so the content remains readable in history.
    /// </summary>
    public async Task DeleteAsync(Guid expectedRevisionId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var current = await ExpectedRevisionAsync(db, expectedRevisionId, UniverseRole.Editor, universeId: null, ct).ConfigureAwait(false);
        if (current.ParentNodeId is not { } parentId)
        {
            throw new DataException(DataErrorCode.Invalid, "The universe itself can't be deleted here.");
        }

        var node = await FindNodeAsync(db, current.NodeId, ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        var rules = await UniverseRules.LoadAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        await EnsureMinimumKeptAsync(db, rules, parentId, rules.Type(node.NodeTypeId), ct).ConfigureAwait(false);

        var subtree = await TreeQuery.SubtreeAsync(db, node.Id, at: null, ct).ConfigureAwait(false);
        var revisionIds = subtree.Select(r => r.RevisionId).ToList();
        if (!revisionIds.Contains(current.Id))
        {
            throw Conflict();
        }

        var revisions = await IdChunks.LoadAsync(revisionIds, chunk =>
            db.NodeRevisions.AsNoTracking().Where(r => chunk.Contains(r.Id)).ToListAsync(ct)).ConfigureAwait(false);
        var nodeIds = revisions.Select(r => r.NodeId).ToList();
        var references = (await IdChunks.LoadAsync(nodeIds, chunk =>
                db.NodeReferences.AsNoTracking()
                    .Where(r => r.ValidTo == null && (chunk.Contains(r.SourceNodeId) || chunk.Contains(r.TargetNodeId)))
                    .ToListAsync(ct)).ConfigureAwait(false))
            .DistinctBy(r => r.Id).ToList();

        // Later than every row this closes, references included, so no interval ends before it starts (A.1).
        var now = WriteTime(revisions.Select(r => r.ValidFrom).Concat(references.Select(r => r.ValidFrom)));
        await CloseAllAsync(db, revisionIds, now, ct).ConfigureAwait(false);
        foreach (var revision in revisions)
        {
            var tombstone = revision.CopyAsNext(NewId(), now, UserId);
            tombstone.IsDeleted = true;
            db.NodeRevisions.Add(tombstone);
        }

        var userId = UserId;
        var agent = Deps.User.AgentTokenId;
        await IdChunks.WriteAsync(references.Select(r => r.Id), chunk =>
            db.NodeReferences
                .Where(r => chunk.Contains(r.Id) && r.ValidTo == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ValidTo, now).SetProperty(r => r.EndedBy, userId).SetProperty(r => r.EndedByAgentTokenId, agent), ct)).ConfigureAwait(false);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Restores a deleted node, with the descendants that were deleted together with it
    /// (same tombstone timestamp), under its old parent (A.4 "Undelete", W-10). References are
    /// not restored. The parent must not be deleted. <paramref name="expectedDeletedAt"/> is the <see cref="DeleteAction.DeletedAt"/> of the
    /// deletion the caller was shown (the delete log): if the node was restored and deleted again since, with other contents, this fails with
    /// <see cref="DataErrorCode.Conflict"/> rather than bringing back a different deletion than the one described.
    /// </summary>
    public async Task<NodeSnapshot> UndeleteAsync(Guid nodeId, DateTime? expectedDeletedAt = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, node.UniverseId, ct).ConfigureAwait(false);
        var tombstone = await CurrentRevisionAsync(db, nodeId, ct).ConfigureAwait(false);
        if (!tombstone.IsDeleted)
        {
            throw new DataException(DataErrorCode.Invalid, "The node isn't deleted.");
        }

        if (expectedDeletedAt is { } shown && tombstone.ValidFrom.Ticks != shown.Ticks)
        {
            throw new DataException(DataErrorCode.Conflict, "This was deleted again since the log was shown. Reload the log and look at what is in it now.");
        }

        if (tombstone.ParentNodeId is { } parentId)
        {
            if ((await CurrentRevisionAsync(db, parentId, ct).ConfigureAwait(false)).IsDeleted)
            {
                throw new DataException(DataErrorCode.Deleted, "Restore its parent first.");
            }

            var rules = await UniverseRules.LoadAsync(db, node.UniverseId, ct).ConfigureAwait(false);
            var parent = await FindNodeAsync(db, parentId, ct).ConfigureAwait(false);
            var siblings = await TreeQuery.LiveChildrenAsync(db, parentId, ct).ConfigureAwait(false);
            EnsureRoomFor(rules.RequireRule(parent.NodeTypeId, node.NodeTypeId), rules.Type(node.NodeTypeId), siblings);
        }

        // Descendants deleted by the same action share its timestamp (A.1 "One write = one timestamp").
        var restored = new List<NodeRevision> { tombstone };
        var frontier = new List<Guid> { nodeId };
        var deletedAt = tombstone.ValidFrom;
        for (var depth = 0; frontier.Count > 0 && depth < TreeQuery.MaxDepth; depth++)
        {
            var level = await IdChunks.LoadAsync(frontier, parents =>
                db.NodeRevisions.AsNoTracking().Current()
                    .Where(r => r.ParentNodeId != null && parents.Contains(r.ParentNodeId.Value) && r.IsDeleted && r.ValidFrom == deletedAt)
                    .ToListAsync(ct)).ConfigureAwait(false);
            restored.AddRange(level);
            frontier = [.. level.Select(r => r.NodeId)];
        }

        var now = WriteTime(restored.Select(r => r.ValidFrom));
        await CloseAllAsync(db, [.. restored.Select(r => r.Id)], now, ct).ConfigureAwait(false);
        var restoredTop = tombstone.CopyAsNext(NewId(), now, UserId);
        restoredTop.IsDeleted = false;
        db.NodeRevisions.Add(restoredTop);
        foreach (var revision in restored.Skip(1))
        {
            var next = revision.CopyAsNext(NewId(), now, UserId);
            next.IsDeleted = false;
            db.NodeRevisions.Add(next);
        }

        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(restoredTop, node.NodeTypeId);
    }

    /// <summary>
    /// Adds a node, its first revision, its empty document if its type has one, and its
    /// auto-created children, all at <paramref name="now"/>. Also used to create a universe's root.
    /// </summary>
    internal NodeRevision AddNodeTree(
        ReunionDbContext db, UniverseRules rules, Guid universeId, Guid? parentNodeId, NodeType type, string name, string sort, DateTime now, string description = "")
    {
        var node = new Node { Id = NewId(), UniverseId = universeId, NodeTypeId = type.Id, CreatedAt = now, CreatedBy = UserId };
        var revision = new NodeRevision
        {
            Id = NewId(),
            NodeId = node.Id,
            UniverseId = universeId,
            ParentNodeId = parentNodeId,
            Name = Protect(universeId, name),
            Description = Protect(universeId, description),
            TagShape = type.DefaultTagShape,
            TagFill = type.DefaultTagFill,
            TagStroke = type.DefaultTagStroke,
            TagBackground = type.DefaultTagBackground,
            Sort = sort,
            ValidFrom = now,
            EditedBy = UserId,
        };
        db.Nodes.Add(node);
        db.NodeRevisions.Add(revision);
        QueueSearch(db, revision, name, description);

        if (type.HasDocument)
        {
            db.DocumentRevisions.Add(new DocumentRevision
            {
                Id = NewId(),
                NodeId = node.Id,
                UniverseId = universeId,
                ContentHtml = Protect(universeId, ""),
                PlainText = Protect(universeId, ""),
                WordCount = 0,
                ValidFrom = now,
                EditedBy = UserId,
            });
        }

        string? lastSort = null;
        foreach (var rule in rules.AutoCreateRules(type.Id))
        {
            var childType = rules.Type(rule.ChildNodeTypeId);
            for (var i = 0; i < rule.MinChildren; i++)
            {
                lastSort = SortKey.Between(lastSort, null);
                AddNodeTree(db, rules, universeId, node.Id, childType, childType.DefaultNewName, lastSort, now);
            }
        }

        return revision;
    }

    /// <summary>
    /// The revision a client edited, after checking <paramref name="role"/> on its universe (or on
    /// <paramref name="universeId"/>, when the caller names one): it must still be current and not deleted.
    /// The access check comes before those two, so someone without access can't learn whether a revision is
    /// current or deleted (only that an ID exists, which UUIDv7s don't let anyone guess).
    /// </summary>
    private async Task<NodeRevision> ExpectedRevisionAsync(ReunionDbContext db, Guid revisionId, UniverseRole role, Guid? universeId, CancellationToken ct)
    {
        var revision = await db.NodeRevisions.AsNoTracking().SingleOrDefaultAsync(r => r.Id == revisionId, ct).ConfigureAwait(false)
            ?? throw NotFound("revision", revisionId);
        await EnsureAsync(universeId ?? revision.UniverseId, role, ct).ConfigureAwait(false);
        if (revision.ValidTo is not null)
        {
            throw Conflict();
        }

        return revision.IsDeleted ? throw new DataException(DataErrorCode.Deleted, "The node is deleted.") : revision;
    }

    private static void EnsureRoomFor(NodeTypeChildRule rule, NodeType type, IEnumerable<TreeQuery.Sibling> siblings)
    {
        if (rule.MaxChildren is { } max && siblings.Count(s => s.NodeTypeId == type.Id) >= max)
        {
            throw new DataException(DataErrorCode.TooManyChildren, $"There can be at most {max} {(max == 1 ? type.Name : type.PluralName)} here.");
        }
    }

    /// <summary>Refuses to take a child of <paramref name="type"/> away from a parent that would drop below <c>MinChildren</c>.</summary>
    private static async Task EnsureMinimumKeptAsync(ReunionDbContext db, UniverseRules rules, Guid parentId, NodeType type, CancellationToken ct)
    {
        var parent = await FindNodeAsync(db, parentId, ct).ConfigureAwait(false);
        if (rules.Rule(parent.NodeTypeId, type.Id) is not { MinChildren: > 0 } rule)
        {
            return;
        }

        var siblings = await TreeQuery.LiveChildrenAsync(db, parentId, ct).ConfigureAwait(false);
        if (siblings.Count(s => s.NodeTypeId == type.Id) - 1 < rule.MinChildren)
        {
            var needed = rule.MinChildren == 1 ? type.Name : type.PluralName;
            throw new DataException(DataErrorCode.TooFewChildren, $"A {rules.Type(parent.NodeTypeId).Name} needs at least {rule.MinChildren} {needed}.");
        }
    }

    /// <summary>Refuses a move that would put a node under itself or one of its descendants.</summary>
    private static async Task EnsureNotAncestorAsync(ReunionDbContext db, Guid nodeId, Guid newParentId, CancellationToken ct)
    {
        Guid? ancestor = newParentId;
        for (var depth = 0; ancestor is { } id; depth++)
        {
            if (id == nodeId)
            {
                throw new DataException(DataErrorCode.Cycle, "A node can't be moved inside itself.");
            }

            if (depth > TreeQuery.MaxDepth)
            {
                throw new DataException(DataErrorCode.Invalid, "The parent chain is too deep.");
            }

            ancestor = await db.NodeRevisions.Current().Where(r => r.NodeId == id).Select(r => r.ParentNodeId).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>The current revisions of the siblings a placement re-keys (A.6 ties); usually none.</summary>
    private static async Task<List<NodeRevision>> LoadRekeyedAsync(ReunionDbContext db, TreeQuery.Placement placement, CancellationToken ct)
    {
        if (placement.Rekeyed.Count == 0)
        {
            return [];
        }

        var nodeIds = placement.Rekeyed.Select(r => r.NodeId).ToList();
        return await IdChunks.LoadAsync(nodeIds, chunk =>
            db.NodeRevisions.AsNoTracking().Current().Where(r => chunk.Contains(r.NodeId)).ToListAsync(ct)).ConfigureAwait(false);
    }

    /// <summary>Gives each re-keyed sibling a new revision with its new sort key, at the write's <paramref name="now"/>.</summary>
    private async Task RekeyAsync(ReunionDbContext db, List<NodeRevision> revisions, TreeQuery.Placement placement, DateTime now, CancellationToken ct)
    {
        if (revisions.Count == 0)
        {
            return;
        }

        await CloseAllAsync(db, [.. revisions.Select(r => r.Id)], now, ct).ConfigureAwait(false);
        var sorts = placement.Rekeyed.ToDictionary(r => r.NodeId, r => r.Sort);
        foreach (var revision in revisions)
        {
            var next = revision.CopyAsNext(NewId(), now, UserId);
            next.Sort = sorts[revision.NodeId];
            db.NodeRevisions.Add(next);
        }
    }

    private static async Task CloseAllAsync(ReunionDbContext db, List<Guid> revisionIds, DateTime now, CancellationToken ct)
    {
        var closed = await IdChunks.WriteAsync(revisionIds, chunk =>
            db.NodeRevisions
                .Where(r => chunk.Contains(r.Id) && r.ValidTo == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.ValidTo, now), ct)).ConfigureAwait(false);
        if (closed != revisionIds.Count)
        {
            throw Conflict();
        }
    }
}
