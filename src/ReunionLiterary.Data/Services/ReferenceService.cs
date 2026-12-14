using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Typed links between nodes (A.4 "Add reference", "Remove reference"; F-24, F-50–F-54).</summary>
public sealed class ReferenceService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>
    /// Links <paramref name="sourceNodeId"/> to <paramref name="targetNodeId"/> with a reference type.
    /// Both must be live nodes in the same universe, allowed by the type's rules; a live duplicate is refused.
    /// </summary>
    public async Task<ReferenceSnapshot> AddAsync(Guid sourceNodeId, Guid targetNodeId, Guid referenceTypeId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var source = await FindNodeAsync(db, sourceNodeId, ct).ConfigureAwait(false);
        var target = await FindNodeAsync(db, targetNodeId, ct).ConfigureAwait(false);
        await EnsureAsync(source.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        if (source.UniverseId != target.UniverseId)
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, "References can't cross universes.");
        }

        var type = await db.ReferenceTypes.AsNoTracking().SingleOrDefaultAsync(t => t.Id == referenceTypeId && t.UniverseId == source.UniverseId, ct).ConfigureAwait(false)
            ?? throw NotFound("reference type", referenceTypeId);
        if (type.IsArchived)
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, $"The reference type {type.Name} is archived.");
        }

        var rules = await db.ReferenceTypeRules.AsNoTracking().Where(r => r.ReferenceTypeId == referenceTypeId).ToListAsync(ct).ConfigureAwait(false);
        if (rules.Count > 0 && !rules.Any(r =>
                (r.SourceNodeTypeId is null || r.SourceNodeTypeId == source.NodeTypeId)
                && (r.TargetNodeTypeId is null || r.TargetNodeTypeId == target.NodeTypeId)))
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, $"A {type.Name} reference isn't allowed between these types.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, source.UniverseId, ct).ConfigureAwait(false);
        foreach (var nodeId in new[] { sourceNodeId, targetNodeId })
        {
            if ((await CurrentRevisionAsync(db, nodeId, ct).ConfigureAwait(false)).IsDeleted)
            {
                throw new DataException(DataErrorCode.Deleted, "Can't reference a deleted node.");
            }
        }

        if (await db.NodeReferences.Current().AnyAsync(r => r.SourceNodeId == sourceNodeId && r.TargetNodeId == targetNodeId && r.ReferenceTypeId == referenceTypeId, ct).ConfigureAwait(false))
        {
            throw new DataException(DataErrorCode.DuplicateReference, "That reference already exists.");
        }

        var reference = new NodeReference
        {
            Id = NewId(),
            UniverseId = source.UniverseId,
            SourceNodeId = sourceNodeId,
            TargetNodeId = targetNodeId,
            ReferenceTypeId = referenceTypeId,
            ValidFrom = WriteTime(),
            CreatedBy = UserId,
        };
        db.NodeReferences.Add(reference);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(reference);
    }

    /// <summary>Ends a live reference (A.4 "Remove reference"): closes it and records who removed it.</summary>
    public async Task RemoveAsync(Guid referenceId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var reference = await db.NodeReferences.AsNoTracking().SingleOrDefaultAsync(r => r.Id == referenceId, ct).ConfigureAwait(false)
            ?? throw NotFound("reference", referenceId);
        await EnsureAsync(reference.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        var now = WriteTime(reference.ValidFrom);
        var userId = UserId;
        var closed = await db.NodeReferences.Where(r => r.Id == referenceId && r.ValidTo == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ValidTo, now).SetProperty(r => r.EndedBy, userId), ct).ConfigureAwait(false);
        if (closed != 1)
        {
            throw Conflict();
        }
    }

    /// <summary>The node's outgoing references at <paramref name="at"/> (or current), F-50.</summary>
    public Task<IReadOnlyList<ReferenceSnapshot>> GetOutgoingAsync(Guid nodeId, DateTime? at = null, CancellationToken ct = default) =>
        QueryAsync(nodeId, r => r.SourceNodeId == nodeId, at, ct);

    /// <summary>References pointing at the node at <paramref name="at"/> (or current): backlinks, F-52.</summary>
    public Task<IReadOnlyList<ReferenceSnapshot>> GetIncomingAsync(Guid nodeId, DateTime? at = null, CancellationToken ct = default) =>
        QueryAsync(nodeId, r => r.TargetNodeId == nodeId, at, ct);

    /// <summary>
    /// Every reference of one type in a universe at <paramref name="at"/> (or current): what a view's
    /// reference filter (F-23) and the linking lists (F-24) are built from, in one query.
    /// </summary>
    public async Task<IReadOnlyList<ReferenceSnapshot>> GetOfTypeAsync(Guid universeId, Guid referenceTypeId, DateTime? at = null, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.NodeReferences.AsNoTracking().AsOf(at)
            .Where(r => r.UniverseId == universeId && r.ReferenceTypeId == referenceTypeId)
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderBy(r => r.ValidFrom).ThenBy(r => r.Id).Select(ToSnapshot)];
    }

    private async Task<IReadOnlyList<ReferenceSnapshot>> QueryAsync(
        Guid nodeId, System.Linq.Expressions.Expression<Func<NodeReference, bool>> filter, DateTime? at, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var node = await FindNodeAsync(db, nodeId, ct).ConfigureAwait(false);
        await EnsureAsync(node.UniverseId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        var rows = await db.NodeReferences.AsNoTracking().AsOf(at).Where(filter).ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderBy(r => r.ValidFrom).ThenBy(r => r.Id).Select(ToSnapshot)];
    }

    private static ReferenceSnapshot ToSnapshot(NodeReference r) =>
        new(r.Id, r.SourceNodeId, r.TargetNodeId, r.ReferenceTypeId, r.ValidFrom, r.ValidTo, r.CreatedBy, r.EndedBy);
}
