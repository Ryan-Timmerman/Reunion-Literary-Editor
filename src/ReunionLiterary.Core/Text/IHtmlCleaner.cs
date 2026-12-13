namespace ReunionLiterary.Core.Text;

/// <summary>
/// Normalizes and sanitizes document HTML before it's stored (F-41.3, W-07.6). Every document
/// save and import goes through it.
/// </summary>
/// <remarks>The real pipeline is <c>DocumentHtmlCleaner</c> in <c>ReunionLiterary.Html</c>; hosts register it.</remarks>
public interface IHtmlCleaner
{
    string Clean(string html);
}

/// <summary>
/// Returns HTML unchanged. For tests only; no host may register it. The data layer has no default
/// cleaner, so a host without a real one fails at startup rather than storing raw HTML.
/// </summary>
public sealed class PassThroughHtmlCleaner : IHtmlCleaner
{
    public string Clean(string html) => html;
}
