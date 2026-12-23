using System.Runtime.CompilerServices;
using Bunit;

namespace ReunionLiterary.UI.Tests.Infrastructure;

/// <summary>
/// How long bUnit's WaitFor... methods wait in both projects that render components. Its default of one second is too short for the first
/// page a run loads on a busy CI machine. A wait ends as soon as its check passes, so a longer limit only slows a test that fails.
/// </summary>
internal static class BunitDefaults
{
    [ModuleInitializer]
    internal static void SetWaitTimeout() => BunitContext.DefaultWaitTimeout = TimeSpan.FromSeconds(30);
}
