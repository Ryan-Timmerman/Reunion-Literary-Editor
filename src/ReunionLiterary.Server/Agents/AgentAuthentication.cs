using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Server.Accounts;

namespace ReunionLiterary.Server.Agents;

/// <summary>The claims an agent's principal carries (W-14.2).</summary>
public static class AgentClaims
{
    /// <summary>The authentication scheme for agent tokens: <c>Authorization: Bearer rla_…</c>.</summary>
    public const string Scheme = "AgentToken";

    /// <summary>The token's ID, which its revisions record (W-14.6).</summary>
    public const string TokenId = "agent_token_id";

    /// <summary>The token's name, for messages and logs.</summary>
    public const string TokenName = "agent_token_name";
}

/// <summary>
/// Signs an agent in from its bearer token (W-14.2): the token must be live, and its user's account neither removed nor disabled. The
/// principal is the user, never an administrator, plus the token's ID. Used only on the MCP endpoint; everywhere else the cookie rules.
/// </summary>
public sealed class AgentTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, TimeProvider clock)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        // Failed sign-ins are limited per address (W-14.8), so tokens can't be guessed at speed. Behind a reverse proxy without
        // forwarded headers every client shares the proxy's address. (The limiter is a singleton: resolving it here is safe.)
        var limiter = Context.RequestServices.GetRequiredService<AgentRateLimiter>();
        var address = Context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (limiter.IsSignInBlocked(address))
        {
            return AuthenticateResult.Fail("Too many failed sign-ins. Try again in a minute.");
        }

        // Its own scope: resolving the data services here, before the agent is known, would fix the request's current user as nobody
        // for the rest of the request (it is scoped), and the tools would then act as that instead of as the agent.
        await using var scope = Context.RequestServices.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var signIn = await services.GetRequiredService<AgentService>().SignInAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted);
        if (signIn is null)
        {
            limiter.RecordFailedSignIn(address);
            return AuthenticateResult.Fail("The token isn't valid, has expired or was revoked.");
        }

        var account = await services.GetRequiredService<UserManager<ReunionIdentityUser>>().FindByIdAsync(signIn.UserId.ToString());
        if (account is null || AccountService.IsDisabled(account, clock.GetUtcNow()))
        {
            limiter.RecordFailedSignIn(address);
            return AuthenticateResult.Fail("The token's account is disabled.");
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, signIn.UserId.ToString()),
                new Claim(ReunionClaimTypes.DisplayName, account.DisplayName),
                new Claim(AgentClaims.TokenId, signIn.TokenId.ToString()),
                new Claim(AgentClaims.TokenName, signIn.TokenName),
            ],
            AgentClaims.Scheme);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AgentClaims.Scheme));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }
}

/// <summary>
/// The agent of the current HTTP request (W-14), as the data services' <see cref="ICurrentUser"/>: its user, never an administrator,
/// with its token. Read from the request's principal, so it can't leak into a Blazor circuit (whose user comes from the cookie).
/// </summary>
public sealed class AgentCurrentUser : ICurrentUser
{
    private AgentCurrentUser(Guid userId, Guid tokenId, string tokenName)
    {
        UserId = userId;
        AgentTokenId = tokenId;
        TokenName = tokenName;
    }

    public Guid UserId { get; }
    public bool IsServerAdmin => false;
    public IUserKeyRing KeyRing => EmptyUserKeyRing.Instance;
    public Guid? AgentTokenId { get; }

    /// <summary>The token's name.</summary>
    public string TokenName { get; }

    /// <summary>The agent the principal is, or null if it isn't one (a person, or nobody).</summary>
    public static AgentCurrentUser? From(ClaimsPrincipal? principal)
    {
        if (principal?.Identity is not { IsAuthenticated: true, AuthenticationType: AgentClaims.Scheme }
            || !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            || !Guid.TryParse(principal.FindFirstValue(AgentClaims.TokenId), out var tokenId))
        {
            return null;
        }

        return new AgentCurrentUser(userId, tokenId, principal.FindFirstValue(AgentClaims.TokenName) ?? "");
    }

    /// <summary>The agent of the request being handled, if there is one.</summary>
    public static AgentCurrentUser? FromRequest(IServiceProvider services) =>
        From(services.GetService<IHttpContextAccessor>()?.HttpContext?.User);
}

/// <summary>Whether a person has a document open for editing (W-14.5: an agent's save then waits). The web host answers from presence.</summary>
public interface IDocumentPresence
{
    bool IsBeingEdited(Guid nodeId);
}

/// <summary>No presence (tests, or a host without it): nobody is ever editing.</summary>
public sealed class NoDocumentPresence : IDocumentPresence
{
    public bool IsBeingEdited(Guid nodeId) => false;
}

/// <summary>
/// The per-token call limit (W-14.8): a fixed one-minute window per token, in memory (one server process). The limit is the
/// <c>AgentCallsPerMinute</c> server setting, read at most every 30 seconds.
/// </summary>
public sealed class AgentRateLimiter(TimeProvider clock)
{
    /// <summary>Failed bearer sign-ins one address may make in a minute before every sign-in from it is refused for the rest of it.</summary>
    public const int FailedSignInsPerMinute = 20;

    private readonly Dictionary<Guid, (long Minute, int Count)> _windows = [];
    private readonly Dictionary<string, (DateTimeOffset Start, int Count)> _failedSignIns = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private (int Limit, DateTimeOffset ReadAt) _limit = (ServerSettingKeys.DefaultNumber(ServerSettingKeys.AgentCallsPerMinute), DateTimeOffset.MinValue);

    /// <summary>Counts a call; false when the token has used up this minute.</summary>
    public async Task<bool> TryTakeAsync(Guid tokenId, Func<Task<int>> readLimit)
    {
        var now = clock.GetUtcNow();
        bool limitIsOld;
        lock (_gate)
        {
            limitIsOld = now - _limit.ReadAt > TimeSpan.FromSeconds(30);
        }

        if (limitIsOld)
        {
            var read = await readLimit().ConfigureAwait(false);
            lock (_gate)
            {
                _limit = (read, now);
            }
        }

        var minute = now.ToUnixTimeSeconds() / 60;
        lock (_gate)
        {
            if (_windows.Count > 10_000)
            {
                foreach (var stale in _windows.Where(w => w.Value.Minute != minute).Select(w => w.Key).ToList())
                {
                    _windows.Remove(stale);
                }
            }

            var (window, count) = _windows.GetValueOrDefault(tokenId);
            count = window == minute ? count + 1 : 1;
            _windows[tokenId] = (minute, count);
            return count <= _limit.Limit;
        }
    }

    /// <summary>
    /// Whether bearer sign-ins from <paramref name="address"/> are refused: it failed <see cref="FailedSignInsPerMinute"/> times within a
    /// minute of its first failure. Checked before the token is looked up, so guessing costs no database work.
    /// </summary>
    public bool IsSignInBlocked(string address)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            return _failedSignIns.TryGetValue(address, out var entry) && now - entry.Start < TimeSpan.FromMinutes(1) && entry.Count >= FailedSignInsPerMinute;
        }
    }

    /// <summary>Counts a failed bearer sign-in from <paramref name="address"/>.</summary>
    public void RecordFailedSignIn(string address)
    {
        var now = clock.GetUtcNow();
        lock (_gate)
        {
            if (_failedSignIns.Count > 10_000)
            {
                foreach (var stale in _failedSignIns.Where(f => now - f.Value.Start >= TimeSpan.FromMinutes(1)).Select(f => f.Key).ToList())
                {
                    _failedSignIns.Remove(stale);
                }
            }

            _failedSignIns[address] = _failedSignIns.TryGetValue(address, out var entry) && now - entry.Start < TimeSpan.FromMinutes(1)
                ? (entry.Start, entry.Count + 1)
                : (now, 1);
        }
    }
}
