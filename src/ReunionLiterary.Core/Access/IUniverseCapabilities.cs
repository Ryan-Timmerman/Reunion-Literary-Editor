namespace ReunionLiterary.Core.Access;

/// <summary>Features that an encrypted universe would turn off (F-112.5, A.13 rule 9).</summary>
public enum UniverseCapability
{
    GroupGrants,
    EveryoneGrants,
    GlobalGrants,
    AdminSelfGrant,
    FullTextSearch,
    Download,
    AdminPasswordResetRecovery,
}

/// <summary>Whether a capability is allowed, and if not, a reason the UI can show.</summary>
public readonly record struct CapabilityResult(bool IsAllowed, string? Reason)
{
    public static CapabilityResult Allowed { get; } = new(true, null);

    public static CapabilityResult Denied(string reason) => new(false, reason);
}

/// <summary>
/// The one check for features encryption turns off (A.13 rule 9). The UI asks it to hide or
/// disable a feature with a reason; services ask it to reject. Neither tests for encryption
/// directly. Until F-112, <see cref="AllowAllUniverseCapabilities"/> allows everything.
/// </summary>
public interface IUniverseCapabilities
{
    ValueTask<CapabilityResult> CheckAsync(Guid universeId, UniverseCapability capability, CancellationToken cancellationToken = default);
}

/// <summary>Allows every capability. Used until encrypted universes exist (F-112).</summary>
public sealed class AllowAllUniverseCapabilities : IUniverseCapabilities
{
    public ValueTask<CapabilityResult> CheckAsync(Guid universeId, UniverseCapability capability, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(CapabilityResult.Allowed);
}
