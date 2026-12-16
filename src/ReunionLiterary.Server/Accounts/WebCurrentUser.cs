using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;

namespace ReunionLiterary.Server.Accounts;

/// <summary>The role claim an administrator's cookie carries.</summary>
public static class ReunionRoles
{
    public const string Admin = "Admin";
}

/// <summary>The claim types the sign-in cookie carries besides Identity's own.</summary>
public static class ReunionClaimTypes
{
    public const string DisplayName = "display_name";
}

/// <summary>
/// The signed-in user of a Blazor circuit (W-01): read from the circuit's authentication state, so a data service acts for exactly
/// that user. Nobody signed in is <see cref="Guid.Empty"/> and not an administrator, who can't read anything. It follows the state
/// when it changes (the provider re-checks the account, so a disabled one stops acting as that user). The state of a Blazor Server
/// circuit is already known when it is read, so reading doesn't wait.
/// </summary>
public sealed class WebCurrentUser : ICurrentUser, IDisposable
{
    private readonly AuthenticationStateProvider _authentication;
    private ClaimsPrincipal? _principal;

    public WebCurrentUser(AuthenticationStateProvider authentication)
    {
        _authentication = authentication;
        authentication.AuthenticationStateChanged += OnChanged;
    }

    /// <summary>The signed-in principal. If the provider doesn't have the state yet nobody is signed in, and the next read asks again.</summary>
    private ClaimsPrincipal Principal
    {
        get
        {
            if (_principal is not null)
            {
                return _principal;
            }

            try
            {
                _principal = _authentication.GetAuthenticationStateAsync().GetAwaiter().GetResult().User;
                return _principal;
            }
            catch (InvalidOperationException)
            {
                return new ClaimsPrincipal(new ClaimsIdentity());
            }
        }
    }

    public Guid UserId =>
        Guid.TryParse(Principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;

    /// <summary>The name to show for the signed-in user; empty when nobody is.</summary>
    public string DisplayName => Principal.FindFirstValue(ReunionClaimTypes.DisplayName) ?? Principal.Identity?.Name ?? string.Empty;

    public bool IsServerAdmin => Principal.IsInRole(ReunionRoles.Admin);

    /// <summary>Whether this is a visitor who hasn't signed in (the guest account, Global universes).</summary>
    public bool IsGuest => GuestPrincipal.IsGuest(Principal);

    public IUserKeyRing KeyRing => EmptyUserKeyRing.Instance;

    public void Dispose() => _authentication.AuthenticationStateChanged -= OnChanged;

    private void OnChanged(Task<AuthenticationState> state) => _principal = state.GetAwaiter().GetResult().User;
}
