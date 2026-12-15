using Microsoft.AspNetCore.Components;

namespace ReunionLiterary.UI.Services;

/// <summary>
/// How a host opens a document (F-42, UI layout decisions, "Tools"): in a new browser tab on the web, in a new
/// window in the Windows app, and in place everywhere else (Android has no windows; the GTK4 backend's second
/// windows aren't proven). Every document has its own URL (<see cref="DocumentUrls"/>), so any of these works
/// from a refresh or a pasted link.
/// </summary>
public interface IDocumentOpener
{
    /// <summary>
    /// Whether a document opens in a new browser tab, so the UI draws an ordinary link with <c>target="_blank"</c>
    /// (a click that a link makes itself isn't blocked as a pop-up; one that has to go through the server is).
    /// Otherwise the UI calls <see cref="OpenAsync"/>.
    /// </summary>
    bool OpensInNewTab { get; }

    /// <summary>Opens the page at <paramref name="url"/> (relative to the app, from <see cref="DocumentUrls"/>).</summary>
    Task OpenAsync(string url);
}

/// <summary>Opens documents by navigating this window to them (Android, Linux; the default).</summary>
public sealed class InPlaceDocumentOpener(NavigationManager navigation) : IDocumentOpener
{
    public bool OpensInNewTab => false;

    public Task OpenAsync(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        navigation.NavigateTo(url);
        return Task.CompletedTask;
    }
}

/// <summary>Opens documents in a new browser tab, through links (the web host). <see cref="OpenAsync"/> is the fallback and navigates in place.</summary>
public sealed class NewTabDocumentOpener(NavigationManager navigation) : IDocumentOpener
{
    public bool OpensInNewTab => true;

    public Task OpenAsync(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        navigation.NavigateTo(url);
        return Task.CompletedTask;
    }
}

/// <summary>The addresses of documents and their history (F-42, F-103), relative to the app.</summary>
public static class DocumentUrls
{
    /// <summary>The editor for a document.</summary>
    public static string Document(Guid universeId, Guid documentNodeId) => $"universe/{universeId:D}/document/{documentNodeId:D}";

    /// <summary>The version history of a document (F-47), optionally with a revision selected.</summary>
    public static string History(Guid universeId, Guid documentNodeId, Guid? revisionId = null) =>
        $"universe/{universeId:D}/document/{documentNodeId:D}/history" + (revisionId is { } id ? $"?revision={id:D}" : "");

    /// <summary>A view page with nothing selected.</summary>
    public static string View(Guid universeId, string viewKey) => $"universe/{universeId:D}/view/{Uri.EscapeDataString(viewKey)}";

    /// <summary>The view page with a node selected (the breadcrumb's links, "back to the list").</summary>
    public static string Node(Guid universeId, string viewKey, Guid nodeId, string? typeKey = null) =>
        $"universe/{universeId:D}/view/{Uri.EscapeDataString(viewKey)}?" + (typeKey is null ? "" : $"type={Uri.EscapeDataString(typeKey)}&") + $"node={nodeId:D}";
}
