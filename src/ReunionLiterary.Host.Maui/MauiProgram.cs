using Microsoft.Extensions.Logging;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.Host.Maui;

public static class MauiProgram
{
    /// <summary>The database file, in the app's private data folder (Windows: LocalAppData; Android: the app's files).</summary>
    public static string DefaultDatabasePath => Path.Combine(FileSystem.AppDataDirectory, "reunion.db");

    /// <summary>The file this run opens: <c>--db</c>, <c>REUNION_DB</c>, the file remembered from the dashboard, or the default (F-111.7).</summary>
    public static string DatabasePath => DatabaseChoice.Resolve(DefaultDatabasePath, Environment.GetCommandLineArgs());

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddMauiBlazorWebView();
        #if WINDOWS
        builder.Services.AddSingleton<IDatabaseFilePicker, WindowsDatabaseFilePicker>();
#elif ANDROID
        builder.Services.AddScoped<IFileSaver, AndroidFileSaver>();
#endif
        builder.Services.AddReunionLocalApp(DatabasePath, defaultDatabasePath: DefaultDatabasePath);

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}

#if WINDOWS
/// <summary>The Windows file dialog, for choosing a database file.</summary>
internal sealed class WindowsDatabaseFilePicker : IDatabaseFilePicker
{
    public async Task<string?> PickAsync() => (await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Open a SQLite database" }))?.FullPath;
}
#endif
