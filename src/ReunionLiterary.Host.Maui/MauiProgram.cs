using Microsoft.Extensions.Logging;
using ReunionLiterary.UI.Hosting;

namespace ReunionLiterary.Host.Maui;

public static class MauiProgram
{
    /// <summary>The database file, in the app's private data folder (Windows: LocalAppData; Android: the app's files).</summary>
    public static string DatabasePath => Path.Combine(FileSystem.AppDataDirectory, "reunion.db");

    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddReunionLocalApp(DatabasePath);

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
