using System.Security.Claims;
using ReunionLiterary.Core.Access;

namespace ReunionLiterary.Server.Accounts;

/// <summary>
/// The identity of a visitor who hasn't signed in, while the server allows Global universes (W-03.5): the built-in guest account. It has
/// no sign-in, never the <see cref="ReunionRoles.Admin"/> role, and what it may read is only what the Global grants give it.
/// </summary>
public static class GuestPrincipal
{
    /// <summary>The authentication type that marks a principal as the guest.</summary>
    public const string AuthenticationType = "ReunionGuest";

    /// <summary>A new guest principal.</summary>
    public static ClaimsPrincipal Create() => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, GuestAccount.UserId.ToString()),
            new Claim(ClaimTypes.Name, GuestAccount.DisplayName),
            new Claim(ReunionClaimTypes.DisplayName, GuestAccount.DisplayName),
        ],
        AuthenticationType));

    /// <summary>Whether this is the guest principal made by <see cref="Create"/>, not a signed-in account.</summary>
    public static bool IsGuest(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.Identity is { IsAuthenticated: true, AuthenticationType: AuthenticationType };
    }
}
