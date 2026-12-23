using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Server.Agents;

/// <summary>
/// The guide as a prompt, for clients that show prompts as commands (W-14.12). Its text is public, but it is refused with the agent
/// switch off and counts against the call limit like the tools: otherwise it would start a person on an interview that can't be saved,
/// and be the one way past the limit.
/// </summary>
[McpServerPromptType]
public sealed class UniverseDesignPrompts(ServerSettingsService serverSettings, AgentToolRunner runner)
{
    /// <summary>The design guide, embedded from <c>UniverseDesignGuide.md</c>.</summary>
    internal static string Guide { get; } = ReadGuide();

    [McpServerPrompt(Name = "design_universe"), Description("Design the structure of a new universe with me.")]
    public Task<string> DesignUniverseAsync(CancellationToken ct = default) => runner.RunAsync(
        async () => await serverSettings.GetBoolAsync(ServerSettingKeys.AllowAgentAccess, ct)
            ? Guide
            : throw new McpException("Agent access is turned off on this server, so designs aren't available."),
        ex => ex.Message);

    private static string ReadGuide()
    {
        const string resource = "ReunionLiterary.Server.Agents.UniverseDesignGuide.md";
        using var stream = typeof(UniverseDesignPrompts).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded resource '{resource}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
