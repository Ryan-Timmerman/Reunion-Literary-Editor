using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReunionLiterary.Data.Access;

namespace ReunionLiterary.Server.Accounts;

/// <summary>
/// Re-checks a circuit's account every minute (W-03.8): a disabled or removed account, a password reset, or a change of
/// administrator (each changes the security stamp) ends that user's session instead of letting an open page carry on.
/// </summary>
public sealed class ReunionAuthenticationStateProvider(ILoggerFactory loggerFactory, IServiceScopeFactory scopes, IOptions<IdentityOptions> options)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    private bool _checkedOnce;

    /// <summary>
    /// A circuit is checked against the account a couple of seconds after it starts, then every minute. The cookie that started it
    /// can be up to <see cref="SecurityStampValidatorOptions.ValidationInterval"/> old, and a demoted or disabled account's old cookie
    /// must not keep an administrator role in a new tab for a whole minute.
    /// </summary>
    protected override TimeSpan RevalidationInterval
    {
        get
        {
            if (_checkedOnce)
            {
                return TimeSpan.FromMinutes(1);
            }

            _checkedOnce = true;
            return TimeSpan.FromSeconds(2);
        }
    }

    protected override async Task<bool> ValidateAuthenticationStateAsync(AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authenticationState);
        if (authenticationState.User.Identity?.IsAuthenticated != true)
        {
            return true;
        }

        // The guest has no account to check: it lasts while the server still lets visitors in, and ends when an administrator turns that off.
        if (GuestPrincipal.IsGuest(authenticationState.User))
        {
            await using var guestScope = scopes.CreateAsyncScope();
            return await guestScope.ServiceProvider.GetRequiredService<GuestAccessService>().IsOpenAsync(cancellationToken).ConfigureAwait(false);
        }

        // A fresh scope: the circuit's own context could be busy with a page's work.
        await using var scope = scopes.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ReunionIdentityUser>>();
        var user = await users.GetUserAsync(authenticationState.User).ConfigureAwait(false);
        if (user is null || await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return false;
        }

        var cookieStamp = authenticationState.User.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        return cookieStamp == await users.GetSecurityStampAsync(user).ConfigureAwait(false);
    }
}
