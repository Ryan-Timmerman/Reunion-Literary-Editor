namespace ReunionLiterary.Core.Access;

/// <summary>
/// Answers whether the current user may act on a universe (W-03). Every data service asks it
/// before reading or writing. Until Phase 6, <see cref="AllowAllUniverseAccess"/> allows
/// everything; Phase 6 replaces it with a check of <c>UniverseAccess</c>, without changing callers.
/// </summary>
public interface IUniverseAccess
{
    /// <summary>Throws <see cref="UniverseAccessDeniedException"/> unless the user has at least <paramref name="required"/>.</summary>
    ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default);
}

/// <summary>Allows every operation. Used until accounts and sharing exist (Phase 6).</summary>
public sealed class AllowAllUniverseAccess : IUniverseAccess
{
    public ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;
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
