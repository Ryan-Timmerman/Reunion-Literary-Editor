using Microsoft.AspNetCore.Identity;

namespace ReunionLiterary.Server.Accounts;

/// <summary>
/// A sign-in account (W-01). Its <see cref="IdentityUser{TKey}.Id"/> is the same GUID as the <c>Users</c> row the rest of the
/// app attributes work to (A.2). Accounts are made only by redeeming an invite or by first-run setup (W-01.2).
/// </summary>
public class ReunionIdentityUser : IdentityUser<Guid>
{
    /// <summary>The name shown for attribution; also stored on the <c>Users</c> row.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Server administrator (W-02.1): the <c>Admin</c> role claim.</summary>
    public bool IsAdmin { get; set; }

    public DateTime CreatedAt { get; set; }
}
