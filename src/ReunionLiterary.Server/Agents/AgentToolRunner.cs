using ModelContextProtocol;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Agents;

/// <summary>
/// What every agent call goes through (W-14): the check that the data services act as this request's agent, the per-token call limit,
/// and turning refusals into messages the agent can act on. Scoped, so it sees the same current user as the tools' services.
/// </summary>
public sealed class AgentToolRunner(
    ServerSettingsService serverSettings, AgentRateLimiter limiter, ICurrentUser currentUser, IServiceProvider services)
{
    /// <summary>The agent of this request; the endpoint only lets agents in, so this is never null there.</summary>
    private AgentCurrentUser Agent => AgentCurrentUser.FromRequest(services) ?? throw new McpException("Sign in with an agent token.");

    /// <summary>Runs <paramref name="tool"/>; <paramref name="denied"/> words an access refusal for the kind of tool.</summary>
    public async Task<T> RunAsync<T>(Func<Task<T>> tool, Func<UniverseAccessDeniedException, string> denied)
    {
        // Fail closed: the data services must act as this request's agent (capped, stamped), never as a person the scope resolved first.
        var agent = Agent;
        if (currentUser.AgentTokenId != agent.AgentTokenId || currentUser.UserId != agent.UserId || currentUser.IsServerAdmin)
        {
            throw new InvalidOperationException("The data services aren't acting as this request's agent.");
        }

        if (!await limiter.TryTakeAsync(agent.AgentTokenId!.Value, () => serverSettings.GetNumberAsync(ServerSettingKeys.AgentCallsPerMinute)))
        {
            throw new McpException("Too many calls this minute. Wait a moment and try again.");
        }

        try
        {
            return await tool();
        }
        catch (UniverseAccessDeniedException ex)
        {
            throw new McpException(denied(ex));
        }
        catch (DataException ex)
        {
            throw new McpException(ex.Message);
        }
    }
}
