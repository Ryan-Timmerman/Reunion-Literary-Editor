using System.Security.Claims;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Server.Accounts;

namespace ReunionLiterary.Server.Tests;

public sealed class GuestPrincipalTests
{
    [Fact]
    public void The_guest_is_signed_in_as_the_guest_account_and_never_an_administrator_W_03_5()
    {
        var guest = GuestPrincipal.Create();

        Assert.True(GuestPrincipal.IsGuest(guest));
        Assert.Equal(GuestAccount.UserId.ToString(), guest.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.False(guest.IsInRole(ReunionRoles.Admin));
    }

    [Fact]
    public void An_ordinary_account_or_nobody_is_not_the_guest_W_03_5()
    {
        var account = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())], "Identity.Application"));

        Assert.False(GuestPrincipal.IsGuest(account));
        Assert.False(GuestPrincipal.IsGuest(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    [Fact]
    public void A_cookie_cannot_claim_to_be_the_guest_by_naming_its_ID_W_03_5()
    {
        // The ID alone doesn't make the guest: only the host's own principal (its authentication type) does.
        var forged = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, GuestAccount.UserId.ToString())], "Identity.Application"));

        Assert.False(GuestPrincipal.IsGuest(forged));
    }
}
