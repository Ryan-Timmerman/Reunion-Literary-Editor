using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Typed links between nodes (A.4 "Add reference", "Remove reference"; F-24, F-50–F-54).</summary>
public sealed class ReferenceService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>
    /// Links <paramref name="sourceNodeId"/> to <paramref name="targetNodeId"/> with a reference type.
    /// Both must be live nodes in the same universe, allowed by the type's rules; a live duplicate is refused.
    /// A type that reads the same from both ends is stored once, lower node ID first, and its rules match either way round.
    /// A timed type takes an optional <paramref name="start"/> and <paramref name="end"/> (<see cref="PartialDate"/>), and the same
    /// pair may be linked again if the start differs; for any other type they must be empty.
    /// </summary>
    public async Task<ReferenceSnapshot> AddAsync(
        Guid sourceNodeId, Guid targetNodeId, Guid referenceTypeId, string? start = null, string? end = null, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var source = await FindNodeAsync(db, sourceNodeId, ct).ConfigureAwait(false);
        var target = await FindNodeAsync(db, targetNodeId, ct).ConfigureAwait(false);
        await EnsureAsync(source.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        if (source.UniverseId != target.UniverseId)
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, "References can't cross universes.");
        }

        if (sourceNodeId == targetNodeId)
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, "A node can't be linked to itself.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, source.UniverseId, ct).ConfigureAwait(false);

        // Read after the lock: a node's type and a reference type's direction can change (an administrator's edit, a change of type),
        // and a check made on what was read before waiting would pass a link the change has since made wrong.
        source = await FindNodeAsync(db, sourceNodeId, ct).ConfigureAwait(false);
        target = await FindNodeAsync(db, targetNodeId, ct).ConfigureAwait(false);
        var type = await db.ReferenceTypes.AsNoTracking().SingleOrDefaultAsync(t => t.Id == referenceTypeId && t.UniverseId == source.UniverseId, ct).ConfigureAwait(false)
            ?? throw NotFound("reference type", referenceTypeId);
        if (type.IsArchived)
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, $"The reference type {type.Name} is archived.");
        }

        var (startText, endText) = CheckPeriod(type, start, end);
        var rules = await db.ReferenceTypeRules.AsNoTracking().Where(r => r.ReferenceTypeId == referenceTypeId && !r.IsArchived).ToListAsync(ct).ConfigureAwait(false);
        if (!PairAllowed(rules, type, source.NodeTypeId, target.NodeTypeId))
        {
            throw new DataException(DataErrorCode.ReferenceNotAllowed, $"A {type.Name} reference isn't allowed between these types.");
        }

        if (!type.IsDirectional && sourceNodeId.CompareTo(targetNodeId) > 0)
        {
            (sourceNodeId, targetNodeId) = (targetNodeId, sourceNodeId);
        }

        foreach (var nodeId in new[] { sourceNodeId, targetNodeId })
        {
            if ((await CurrentRevisionAsync(db, nodeId, ct).ConfigureAwait(false)).IsDeleted)
            {
                throw new DataException(DataErrorCode.Deleted, "Can't reference a deleted node.");
            }
        }

        await EnsureNoDuplicateAsync(db, type, sourceNodeId, targetNodeId, startText, except: null, ct).ConfigureAwait(false);

        var reference = new NodeReference
        {
            Id = NewId(),
            UniverseId = source.UniverseId,
            SourceNodeId = sourceNodeId,
            TargetNodeId = targetNodeId,
            ReferenceTypeId = referenceTypeId,
            StartText = ProtectDate(source.UniverseId, startText),
            EndText = ProtectDate(source.UniverseId, endText),
            ValidFrom = WriteTime(),
            CreatedBy = UserId,
        };
        db.NodeReferences.Add(reference);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(reference);
    }

    /// <summary>
    /// Changes a timed link's dates: like every versioned row, the old row is closed and a new one written, so the history shows what
    /// they were. Returns the new row (with a new ID). The type must be timed.
    /// </summary>
    public async Task<ReferenceSnapshot> UpdatePeriodAsync(Guid referenceId, string? start, string? end, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var current = await db.NodeReferences.AsNoTracking().SingleOrDefaultAsync(r => r.Id == referenceId, ct).ConfigureAwait(false)
            ?? throw NotFound("reference", referenceId);
        await EnsureAsync(current.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        await LockAsync(db, current.UniverseId, ct).ConfigureAwait(false);
        var type = await db.ReferenceTypes.AsNoTracking().SingleAsync(t => t.Id == current.ReferenceTypeId, ct).ConfigureAwait(false);
        if (!type.IsTimed)
        {
            throw new DataException(DataErrorCode.Invalid, $"{type.Name} links don't have periods.");
        }

        var (startText, endText) = CheckPeriod(type, start, end);
        await EnsureNoDuplicateAsync(db, type, current.SourceNodeId, current.TargetNodeId, startText, except: referenceId, ct).ConfigureAwait(false);

        var now = WriteTime(current.ValidFrom);
        var userId = UserId;
        await EndAsync(db, referenceId, now, ct).ConfigureAwait(false);

        var next = new NodeReference
        {
            Id = NewId(),
            UniverseId = current.UniverseId,
            SourceNodeId = current.SourceNodeId,
            TargetNodeId = current.TargetNodeId,
            ReferenceTypeId = current.ReferenceTypeId,
            StartText = ProtectDate(current.UniverseId, startText),
            EndText = ProtectDate(current.UniverseId, endText),
            ValidFrom = now,
            CreatedBy = userId,
        };
        db.NodeReferences.Add(next);
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        return ToSnapshot(next);
    }

    /// <summary>
    /// Whether a type's live rules allow a link between two node types: a type with no live rules allows any pair, and one that reads the
    /// same from both ends matches either way round. One definition, so adding a link and changing a node's type can't disagree.
    /// </summary>
    internal static bool PairAllowed(IReadOnlyList<ReferenceTypeRule> liveRules, ReferenceType type, Guid sourceTypeId, Guid targetTypeId) =>
        liveRules.Count == 0 || liveRules.Any(r => Allows(r, sourceTypeId, targetTypeId) || (!type.IsDirectional && Allows(r, targetTypeId, sourceTypeId)));

    private static bool Allows(ReferenceTypeRule rule, Guid sourceTypeId, Guid targetTypeId) =>
        (rule.SourceNodeTypeId is null || rule.SourceNodeTypeId == sourceTypeId) && (rule.TargetNodeTypeId is null || rule.TargetNodeTypeId == targetTypeId);

    /// <summary>The dates a link may carry: none unless the type is timed, each empty or a valid <see cref="PartialDate"/>, start not after end.</summary>
    private static (string Start, string End) CheckPeriod(ReferenceType type, string? start, string? end)
    {
        var from = start?.Trim() ?? "";
        var to = end?.Trim() ?? "";
        if (!type.IsTimed)
        {
            return from.Length == 0 && to.Length == 0
                ? ("", "")
                : throw new DataException(DataErrorCode.Invalid, $"{type.Name} links don't have periods.");
        }

        if (!PartialDate.IsValid(from) || !PartialDate.IsValid(to))
        {
            throw new DataException(DataErrorCode.Invalid, "Dates are written as a year (1955), a month (1955-06) or a day (1955-06-12).");
        }

        return PartialDate.IsAfter(from, to)
            ? throw new DataException(DataErrorCode.Invalid, "A period can't start after it ends.")
            : (from, to);
    }

    /// <summary>
    /// A live link of the same type between the same two nodes is a duplicate, unless the type is timed and the start differs
    /// (married in 1955, again in 1990). Read through the protector, under the universe lock.
    /// </summary>
    private async Task EnsureNoDuplicateAsync(
        ReunionDbContext db, ReferenceType type, Guid sourceNodeId, Guid targetNodeId, string startText, Guid? except, CancellationToken ct)
    {
        var live = await db.NodeReferences.AsNoTracking().Current()
            .Where(r => r.SourceNodeId == sourceNodeId && r.TargetNodeId == targetNodeId && r.ReferenceTypeId == type.Id && r.Id != except)
            .ToListAsync(ct).ConfigureAwait(false);
        if (live.Any(r => !type.IsTimed || UnprotectDate(r.UniverseId, r.StartText) == startText))
        {
            throw new DataException(DataErrorCode.DuplicateReference, "That reference already exists.");
        }
    }

    /// <summary>Ends a live reference (A.4 "Remove reference"): closes it and records who removed it.</summary>
    public async Task RemoveAsync(Guid referenceId, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var reference = await db.NodeReferences.AsNoTracking().SingleOrDefaultAsync(r => r.Id == referenceId, ct).ConfigureAwait(false)
            ?? throw NotFound("reference", referenceId);
        await EnsureAsync(reference.UniverseId, UniverseRole.Editor, ct).ConfigureAwait(false);
        await EndAsync(db, referenceId, WriteTime(reference.ValidFrom), ct).ConfigureAwait(false);
    }

    /// <summary>Closes a live link, recording who did (and which agent for them, W-14.6).</summary>
    private async Task EndAsync(ReunionDbContext db, Guid referenceId, DateTime now, CancellationToken ct)
    {
        var userId = UserId;
        var agent = Deps.User.AgentTokenId;
        var closed = await db.NodeReferences.Where(r => r.Id == referenceId && r.ValidTo == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ValidTo, now).SetProperty(r => r.EndedBy, userId).SetProperty(r => r.EndedByAgentTokenId, agent), ct)
            .ConfigureAwait(false);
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

    private ReferenceSnapshot ToSnapshot(NodeReference r) =>
        new(r.Id, r.SourceNodeId, r.TargetNodeId, r.ReferenceTypeId, r.ValidFrom, r.ValidTo, r.CreatedBy, r.EndedBy,
            UnprotectDate(r.UniverseId, r.StartText), UnprotectDate(r.UniverseId, r.EndText), r.AgentTokenId);
}
