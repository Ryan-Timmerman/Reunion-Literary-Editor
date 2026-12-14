namespace ReunionLiterary.Core.Build;

/// <summary>Which kind of build is running (F-05.3).</summary>
public enum ReleaseChannel
{
    /// <summary>A released build: protected universes open normally.</summary>
    Stable,

    /// <summary>A pre-release (<c>1.4.0-beta.2</c>, <c>-rc.1</c>): protected universes open read-only (F-05.5).</summary>
    Beta,

    /// <summary>A developer's own build: also read-only for protected universes.</summary>
    Dev,
}

/// <summary>Works out the <see cref="ReleaseChannel"/> of a build from its version (F-05.3).</summary>
public static class ReleaseChannels
{
    /// <summary>
    /// A SemVer pre-release suffix means Beta (<c>1.4.0-beta.2</c>, <c>2.0.0-rc.1</c>); a suffix of <c>dev</c>, a missing
    /// version, <c>0.0.0</c> or a debug build means Dev; anything else is Stable. Build metadata (<c>+abc123</c>) is ignored.
    /// </summary>
    public static ReleaseChannel FromVersion(string? version, bool isDebugBuild = false)
    {
        if (isDebugBuild || string.IsNullOrWhiteSpace(version))
        {
            return ReleaseChannel.Dev;
        }

        var core = version.Trim();
        var plus = core.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            core = core[..plus];
        }

        var dash = core.IndexOf('-', StringComparison.Ordinal);
        var numbers = dash >= 0 ? core[..dash] : core;
        if (numbers is "0.0.0" or "0.0.0.0" || (dash >= 0 && core[(dash + 1)..].StartsWith("dev", StringComparison.OrdinalIgnoreCase)))
        {
            return ReleaseChannel.Dev;
        }

        return dash >= 0 ? ReleaseChannel.Beta : ReleaseChannel.Stable;
    }

    /// <summary>
    /// Whether a protected universe opens read-only on this channel until the user unlocks it (F-05.5). Stable builds behave
    /// normally.
    /// </summary>
    public static bool OpensProtectedReadOnly(ReleaseChannel channel) => channel != ReleaseChannel.Stable;
}
