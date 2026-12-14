using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Shared plumbing: contexts, the access check, content protection, timestamps, errors.</summary>
public abstract class DataServiceBase(DataServiceDependencies deps)
{
    protected DataServiceDependencies Deps { get; } = deps;

    protected Guid UserId => Deps.User.UserId;

    /// <summary>A short-lived context that acts for the current user (A.11: row-level security filters by it).</summary>
    protected async Task<ReunionDbContext> OpenAsync(CancellationToken ct)
    {
        var db = await Deps.DbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.SetSessionUser(Deps.User.UserId, Deps.User.IsServerAdmin);
        return db;
    }

    /// <summary>
    /// A context for the few operations that run before anyone is signed in (redeeming an invite, first-run setup): the host has
    /// already checked the token, so it speaks as an administrator for this one operation (A.11 "Session identity").
    /// </summary>
    protected async Task<ReunionDbContext> OpenSystemAsync(CancellationToken ct)
    {
        var db = await Deps.DbFactory.CreateDbContextAsync(ct).ConfigureAwait(false);
        db.SetSessionUser(Guid.Empty, isAdmin: true);
        return db;
    }

    protected ValueTask EnsureAsync(Guid universeId, UniverseRole role, CancellationToken ct) =>
        Deps.Access.EnsureAsync(universeId, role, ct);

    /// <summary>
    /// Takes the universe's write lock (A.1 "Concurrent writes"). Call it right after beginning the
    /// transaction, before any check that reads the tree, so the checks still hold when the write lands.
    /// </summary>
    protected static Task LockAsync(ReunionDbContext db, Guid universeId, CancellationToken ct) => db.LockUniverseAsync(universeId, ct);

    /// <summary>Locks a group (or everyone, with null) before changing its members or its grants. Take it before any universe lock.</summary>
    protected static Task LockAudienceAsync(ReunionDbContext db, Guid? audienceId, CancellationToken ct) => db.LockAudienceAsync(audienceId, ct);

    protected string Protect(Guid universeId, string plaintext) => Deps.Protector.Protect(universeId, plaintext);

    protected string Unprotect(Guid universeId, string stored) => Deps.Protector.Unprotect(universeId, stored);

    protected Guid NewId() => Ids.New(Deps.Clock);

    /// <summary>
    /// The one <c>now</c> for a write (A.1): the clock's time, unless a row being replaced is at
    /// or after it, in which case one microsecond after the latest such row.
    /// </summary>
    protected DateTime WriteTime(params IEnumerable<DateTime> previousValidFroms)
    {
        DateTime? latest = previousValidFroms.Any() ? previousValidFroms.Max() : null;
        return UtcTime.NextValidFrom(latest, UtcTime.Now(Deps.Clock));
    }

    protected NodeSnapshot ToSnapshot(NodeRevision r, Guid nodeTypeId) => new(
        r.NodeId,
        r.UniverseId,
        nodeTypeId,
        r.ParentNodeId,
        Unprotect(r.UniverseId, r.Name),
        Unprotect(r.UniverseId, r.Description),
        new Tag((TagShape)r.TagShape, r.TagFill, r.TagStroke, r.TagBackground),
        r.Sort,
        r.IsDeleted,
        r.Id,
        r.ValidFrom,
        r.ValidTo,
        r.EditedBy);

    protected DocumentSnapshot ToSnapshot(DocumentRevision r) => new(
        r.NodeId,
        r.Id,
        Unprotect(r.UniverseId, r.ContentHtml),
        Unprotect(r.UniverseId, r.PlainText),
        r.WordCount,
        r.ValidFrom,
        r.ValidTo,
        r.EditedBy);

    /// <summary>The node's identity row, or <see cref="DataErrorCode.NotFound"/>.</summary>
    protected static async Task<Node> FindNodeAsync(ReunionDbContext db, Guid nodeId, CancellationToken ct) =>
        await db.Nodes.AsNoTracking().SingleOrDefaultAsync(n => n.Id == nodeId, ct).ConfigureAwait(false)
        ?? throw NotFound("node", nodeId);

    /// <summary>The node's current metadata revision.</summary>
    protected static async Task<NodeRevision> CurrentRevisionAsync(ReunionDbContext db, Guid nodeId, CancellationToken ct) =>
        await db.NodeRevisions.AsNoTracking().Current().SingleOrDefaultAsync(r => r.NodeId == nodeId, ct).ConfigureAwait(false)
        ?? throw NotFound("node", nodeId);

    /// <summary>
    /// Closes one current row (A.4 "Close") if it is still the current one. Zero rows means
    /// someone else changed it first (R-04).
    /// </summary>
    protected static async Task CloseAsync<T>(DbSet<T> rows, Guid id, DateTime now, CancellationToken ct)
        where T : class, IVersioned
    {
        var closed = await rows
            .Where(r => EF.Property<Guid>(r, "Id") == id && r.ValidTo == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => EF.Property<DateTime?>(r, "ValidTo"), now), ct)
            .ConfigureAwait(false);
        if (closed != 1)
        {
            throw Conflict();
        }
    }

    /// <summary>Saves, turning a unique-index violation into <see cref="DataErrorCode.Conflict"/>.</summary>
    protected static async Task SaveAsync(ReunionDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
        {
            throw new DataException(DataErrorCode.Conflict, "Someone else changed this at the same time. Reload and try again.", ex);
        }
    }

    protected static DataException NotFound(string what, Guid id) =>
        new(DataErrorCode.NotFound, $"The {what} {id} doesn't exist.");

    protected static DataException Conflict() =>
        new(DataErrorCode.Conflict, "This was changed since it was loaded. Reload and try again.");
}
