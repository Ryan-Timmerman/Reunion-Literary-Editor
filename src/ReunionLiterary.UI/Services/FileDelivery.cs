using Microsoft.JSInterop;

namespace ReunionLiterary.UI.Services;

/// <summary>
/// How a host gives the user a file (F-17, F-46, F-81): the web host starts a browser download; the local apps write the file to the
/// Downloads folder, because a download from the app's own web view isn't dependable on every platform (Android has its own saver).
/// </summary>
public interface IFileSaver
{
    /// <summary>Gives the user the file and says what happened ("Downloaded manuscript.docx", "Saved to C:\...\manuscript.docx").</summary>
    Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default);
}

/// <summary>Puts text on the clipboard (F-46.2, F-46.3, F-17.5).</summary>
public interface IRichClipboard
{
    /// <summary>
    /// Copies <paramref name="plainText"/> and, when given, <paramref name="html"/> as the styled version a word processor pastes.
    /// False when the clipboard refused: the browser only allows it on HTTPS (or localhost) and from a click.
    /// </summary>
    Task<bool> CopyAsync(string plainText, string? html = null);
}

/// <summary>The browser-side helpers (wwwroot/export.js), loaded the first time they're needed.</summary>
public sealed class BrowserExports(IJSRuntime js) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    private async Task<IJSObjectReference> ModuleAsync(CancellationToken ct)
    {
        try
        {
            return _module ??= await js.InvokeAsync<IJSObjectReference>("import", ct, "./_content/ReunionLiterary.UI/export.js").ConfigureAwait(false);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException("The browser couldn't load the export script.", ex);
        }
    }

    /// <summary>Starts a browser download; <see cref="InvalidOperationException"/> if the browser can't (the script is missing, say).</summary>
    public async Task DownloadAsync(string fileName, string contentType, byte[] data, CancellationToken ct)
    {
        var module = await ModuleAsync(ct).ConfigureAwait(false);
        using var stream = new MemoryStream(data, writable: false);
        using var reference = new DotNetStreamReference(stream);
        try
        {
            await module.InvokeVoidAsync("downloadStream", ct, fileName, contentType, reference).ConfigureAwait(false);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException("The browser couldn't start the download.", ex);
        }
    }

    public async Task<bool> CopyAsync(string plainText, string? html)
    {
        try
        {
            var module = await ModuleAsync(CancellationToken.None).ConfigureAwait(false);
            return await module.InvokeAsync<bool>("copyRich", plainText, html).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or JSDisconnectedException)
        {
            return false; // the script couldn't load, or the connection went away
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // The circuit is gone; the browser has already dropped the module.
            }
        }
    }
}

/// <summary>The web host's saver: a browser download.</summary>
public sealed class BrowserFileSaver(BrowserExports browser) : IFileSaver
{
    public async Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
    {
        await browser.DownloadAsync(fileName, contentType, data, ct).ConfigureAwait(false);
        return $"Downloaded {fileName}.";
    }
}

/// <summary>The local apps' saver: the file goes to the user's Downloads folder, under a name that isn't taken.</summary>
public sealed class DownloadsFolderFileSaver(Func<string>? downloads = null) : IFileSaver
{
    private readonly Func<string> _downloads = downloads ?? DefaultFolder;

    public async Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
    {
        var folder = _downloads();
        Directory.CreateDirectory(folder);
        var path = FreePath(folder, Path.GetFileName(fileName));
        await File.WriteAllBytesAsync(path, data, ct).ConfigureAwait(false);
        return $"Saved to {path}.";
    }

    /// <summary>The name in <paramref name="folder"/>, or "name (2).ext" and so on if that's taken, so an export never replaces another file.</summary>
    internal static string FreePath(string folder, string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var path = Path.Combine(folder, fileName);
        for (var n = 2; File.Exists(path); n++)
        {
            path = Path.Combine(folder, $"{name} ({n}){extension}");
        }

        return path;
    }

    private static string DefaultFolder() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
}

/// <summary>The clipboard through the browser engine's own API: the web host, and the local apps' web views where they allow it.</summary>
public sealed class BrowserClipboard(BrowserExports browser) : IRichClipboard
{
    public Task<bool> CopyAsync(string plainText, string? html = null) => browser.CopyAsync(plainText, html);
}

/// <summary>Characters a file name can't have on Windows (the strictest of the platforms), made safe for a download name.</summary>
public static class ExportFileNames
{
    // Listed here because Path.GetInvalidFileNameChars knows only '/' and NUL on Linux and Android.
    private const string Invalid = "\\/:*?\"<>|";

    /// <summary>"Way of Kings" → "Way of Kings.docx": invalid characters become spaces, runs of spaces one, and an empty name "export".</summary>
    public static string For(string title, string extension)
    {
        ArgumentNullException.ThrowIfNull(title);
        var cleaned = string.Join(' ', new string([.. title.Select(c => Invalid.Contains(c, StringComparison.Ordinal) || char.IsControl(c) ? ' ' : c)])
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (cleaned.Length > 100)
        {
            cleaned = cleaned[..100].TrimEnd();
        }

        return (cleaned.Length == 0 ? "export" : cleaned) + extension;
    }
}
