namespace ReunionLiterary.Core.Protection;

/// <summary>
/// The universe keys a user has unlocked in this session (A.13 rule 6), held by
/// <see cref="Access.ICurrentUser"/>. Empty until F-112, which defines how keys get here.
/// </summary>
public interface IUserKeyRing
{
    /// <summary>The key for one key version of a universe, if this session has it.</summary>
    bool TryGetKey(Guid universeId, int keyVersion, out ReadOnlyMemory<byte> key);
}

/// <summary>A key ring with no keys.</summary>
public sealed class EmptyUserKeyRing : IUserKeyRing
{
    public static EmptyUserKeyRing Instance { get; } = new();

    private EmptyUserKeyRing()
    {
    }

    public bool TryGetKey(Guid universeId, int keyVersion, out ReadOnlyMemory<byte> key)
    {
        key = default;
        return false;
    }
}
