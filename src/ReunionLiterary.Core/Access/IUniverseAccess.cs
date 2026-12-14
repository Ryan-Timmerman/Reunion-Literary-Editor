namespace ReunionLiterary.Core.Access;

/// <summary>
/// Answers whether the current user may act on a universe (W-03). Every data service asks it
/// before reading or writing. The local apps use <see cref="AllowAllUniverseAccess"/>; the server
/// checks <c>UniverseAccess</c> (Phase 6), without changing callers.
/// </summary>
public interface IUniverseAccess
{
    /// <summary>Throws <see cref="UniverseAccessDeniedException"/> unless the user has at least <paramref name="required"/>.</summary>
    ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default);

    /// <summary>
    /// The user's role in one universe; <see cref="UniverseRole.None"/> if they have none (or it doesn't exist).
    /// The default works it out from <see cref="EnsureAsync"/>; the server reads it directly.
    /// </summary>
    async ValueTask<UniverseRole> GetRoleAsync(Guid universeId, CancellationToken cancellationToken = default)
    {
        foreach (var role in new[] { UniverseRole.Owner, UniverseRole.Manager, UniverseRole.Editor, UniverseRole.Viewer })
        {
            try
            {
                await EnsureAsync(universeId, role, cancellationToken).ConfigureAwait(false);
                return role;
            }
            catch (UniverseAccessDeniedException)
            {
            }
        }

        return UniverseRole.None;
    }

    /// <summary>
    /// The query form (W-03.10): every universe the user can read, with their role in each, in one read. Null
    /// means this implementation can't list them, so a caller checks universes one at a time.
    /// </summary>
    ValueTask<UniverseAccessScope?> GetScopeAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<UniverseAccessScope?>(null);
}

/// <summary>
/// The universes a user can read. Either everything (the local apps, which have no sharing) or a list with the
/// user's role in each.
/// </summary>
public sealed class UniverseAccessScope
{
    private readonly IReadOnlyDictionary<Guid, UniverseRole> _roles;

    private UniverseAccessScope(bool isEverything, IReadOnlyDictionary<Guid, UniverseRole> roles)
    {
        IsEverything = isEverything;
        _roles = roles;
    }

    /// <summary>Every universe, as Owner.</summary>
    public static UniverseAccessScope Everything { get; } = new(true, new Dictionary<Guid, UniverseRole>());

    /// <summary>Whether there is no sharing to apply: every universe is readable.</summary>
    public bool IsEverything { get; }

    /// <summary>The user's role in a universe: Owner when <see cref="IsEverything"/>, else None if they can't read it.</summary>
    public UniverseRole RoleIn(Guid universeId) =>
        IsEverything ? UniverseRole.Owner : _roles.GetValueOrDefault(universeId, UniverseRole.None);

    /// <summary>The IDs of the universes the user can read; empty when <see cref="IsEverything"/> (there is no list to give).</summary>
    public IReadOnlyCollection<Guid> ReadableIds() => IsEverything ? [] : [.. _roles.Where(r => r.Value >= UniverseRole.Viewer).Select(r => r.Key)];

    /// <summary>Whether the user can read the universe.</summary>
    public bool CanRead(Guid universeId) => RoleIn(universeId) >= UniverseRole.Viewer;

    /// <summary>A scope of exactly these universes.</summary>
    public static UniverseAccessScope Of(IReadOnlyDictionary<Guid, UniverseRole> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        return new UniverseAccessScope(false, roles);
    }
}

/// <summary>Allows every operation. Used by the local apps and the development web host, which have no sharing.</summary>
public sealed class AllowAllUniverseAccess : IUniverseAccess
{
    public ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public ValueTask<UniverseRole> GetRoleAsync(Guid universeId, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(UniverseRole.Owner);

    public ValueTask<UniverseAccessScope?> GetScopeAsync(CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<UniverseAccessScope?>(UniverseAccessScope.Everything);
}

/// <summary>The current user lacks the role an operation needs.</summary>
public sealed class UniverseAccessDeniedException : Exception
{
    public UniverseAccessDeniedException()
    {
    }

    public UniverseAccessDeniedException(string message)
        : base(message)
    {
    }

    public UniverseAccessDeniedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public UniverseAccessDeniedException(Guid universeId, UniverseRole required)
        : base($"This needs the {required} role on universe {universeId}.")
    {
        UniverseId = universeId;
        Required = required;
    }

    public Guid UniverseId { get; }
    public UniverseRole Required { get; }
}
