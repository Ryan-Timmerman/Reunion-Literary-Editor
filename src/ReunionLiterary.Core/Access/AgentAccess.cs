namespace ReunionLiterary.Core.Access;

/// <summary>
/// Where a universe stands on agent access (W-14.3). Stored as integers: never renumber. Only <see cref="Approved"/> lets agents in.
/// </summary>
public enum AgentAccessState
{
    /// <summary>Agents can't use the universe (the default, and what turning it off leaves).</summary>
    Off = 0,

    /// <summary>An Owner or Manager asked for agent access; a server administrator hasn't decided yet.</summary>
    Requested = 1,

    /// <summary>A server administrator approved it: agents may use the universe, within their user's role.</summary>
    Approved = 2,

    /// <summary>A server administrator turned the request down.</summary>
    Denied = 3,
}

/// <summary>The rules for what an agent may do (W-14.4), in one place so the access service and the tests agree.</summary>
public static class AgentRules
{
    /// <summary>The highest role an agent ever has: never Manager or Owner, whatever its user's role.</summary>
    public const UniverseRole MaxRole = UniverseRole.Editor;

    /// <summary>Whether <paramref name="cap"/> is a role a token can be capped at: Viewer or Editor.</summary>
    public static bool IsValidCap(UniverseRole cap) => cap is UniverseRole.Viewer or UniverseRole.Editor;

    /// <summary>
    /// The agent's role: its user's role, lowered to the token's cap and to <see cref="MaxRole"/>; <see cref="UniverseRole.None"/> unless
    /// the server allows agents and the universe is <see cref="AgentAccessState.Approved"/>.
    /// </summary>
    public static UniverseRole Effective(UniverseRole userRole, UniverseRole tokenCap, bool serverAllows, AgentAccessState universeState)
    {
        if (!serverAllows || universeState != AgentAccessState.Approved || userRole < UniverseRole.Viewer || !IsValidCap(tokenCap))
        {
            return UniverseRole.None;
        }

        var role = userRole < tokenCap ? userRole : tokenCap;
        return role < MaxRole ? role : MaxRole;
    }
}
