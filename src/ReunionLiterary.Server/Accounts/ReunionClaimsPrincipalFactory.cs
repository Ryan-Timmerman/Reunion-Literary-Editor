using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace ReunionLiterary.Server.Accounts;

/// <summary>Adds the <c>Admin</c> role claim for an administrator, and the display name, to the sign-in cookie.</summary>
public sealed class ReunionClaimsPrincipalFactory(UserManager<ReunionIdentityUser> userManager, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ReunionIdentityUser>(userManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ReunionIdentityUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);
        identity.AddClaim(new Claim(ReunionClaimTypes.DisplayName, user.DisplayName));
        if (user.IsAdmin)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, ReunionRoles.Admin));
        }

        return identity;
    }
}
