namespace ReunionLiterary.Core.Access;

/// <summary>
/// The built-in guest account (Global visibility): the identity a visitor who hasn't signed in acts as, once an administrator has turned
/// Global sharing on. It has a <c>Users</c> row (so access rows can point at it) but no sign-in, and it only ever gets the Global grant's
/// Viewer role. Never renumber the ID: the PostgreSQL recompute functions and policies name it.
/// </summary>
public static class GuestAccount
{
    /// <summary>The guest's user ID.</summary>
    public static readonly Guid UserId = new("00000000-0000-7000-8000-000000000001");

    /// <summary>The name shown for the guest.</summary>
    public const string DisplayName = "Guest";
}
