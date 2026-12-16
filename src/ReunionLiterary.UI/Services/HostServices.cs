using System.Reflection;
using ReunionLiterary.Core.Build;

namespace ReunionLiterary.UI.Services;

/// <summary>
/// Whether the host has accounts and who is signed in (the web host does; the local apps have one implicit user, W-01.6). The
/// shared UI shows "signed in as", "Sign out" and the sharing, group and administration pages only when it does.
/// </summary>
public interface IHostAccount
{
    /// <summary>True on a server with accounts and sharing; false for a local app or the development web host.</summary>
    bool HasAccounts { get; }

    /// <summary>The name shown for the signed-in user.</summary>
    string DisplayName { get; }

    /// <summary>Where a form POSTs to sign out.</summary>
    string SignOutPath { get; }

    /// <summary>True for a visitor who hasn't signed in (Global universes): read-only, with a link to sign in instead of an account.</summary>
    bool IsGuest => false;
}

/// <summary>The local apps: one implicit user, no sign-in.</summary>
internal sealed class LocalHostAccount : IHostAccount
{
    public bool HasAccounts => false;

    public string DisplayName => string.Empty;

    public string SignOutPath => string.Empty;
}

/// <summary>
/// What this running build and instance are (F-05): the release channel, and the label and color a server can show on every page
/// so a test server is obvious at a glance (F-05.6).
/// </summary>
public sealed record InstanceInfo(ReleaseChannel Channel, string? Label = null, string? Color = null)
{
    /// <summary>The channel of the running build, from its assembly's informational version (F-05.3).</summary>
    public static InstanceInfo ForThisBuild(string? label = null, string? color = null)
    {
        var version = typeof(InstanceInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
#if DEBUG
        const bool debug = true;
#else
        const bool debug = false;
#endif
        return new InstanceInfo(ReleaseChannels.FromVersion(version, debug), label, color);
    }
}

/// <summary>Assemblies, besides the UI's own, whose pages the router should find (the web host's sign-in pages).</summary>
public sealed record AdditionalRouteAssemblies(IReadOnlyList<Assembly> Assemblies);
