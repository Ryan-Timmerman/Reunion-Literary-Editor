using System.Runtime.Versioning;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;

[assembly: SupportedOSPlatform("linux")]

namespace ReunionLiterary.Host.Linux;

/// <summary>The Linux entry point (MAUI's GTK4 backend).</summary>
public sealed class Program : GtkMauiApplication
{
    /// <summary>
    /// The database file: <c>~/.local/share/net.reunionliterary.editor/reunion.db</c> (XDG data home). The GTK4
    /// backend doesn't implement MAUI's <c>FileSystem.AppDataDirectory</c>, so .NET's own folder is used.
    /// </summary>
    public static string DefaultDatabasePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "net.reunionliterary.editor",
        "reunion.db");

    /// <summary>The file this run opens: <c>--db</c>, <c>REUNION_DB</c>, the file remembered from the dashboard, or the default (F-111.7).</summary>
    public static string DatabasePath => DatabaseChoice.Resolve(DefaultDatabasePath, Environment.GetCommandLineArgs());

    // GTK reads any argument it is given as a file to open, and quits ("This application can not open files"). The app reads its
    // own arguments (--db) from the environment, so GTK is given none.
    public static void Main() => new Program().Run([]);

    protected override MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<App>();
        builder.AddLinuxGtk4Essentials();
        builder.Services.AddLinuxGtk4BlazorWebView();

        builder.Services.AddReunionLocalApp(DatabasePath, defaultDatabasePath: DefaultDatabasePath);
        return builder.Build();
    }
}

/// <summary>One window with the shared UI.</summary>
public sealed class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new MainPage()) { Title = "Reunion Literary Editor" };
}

/// <summary>The same BlazorWebView setup as the MAUI host, on GTK4.</summary>
public sealed class MainPage : ContentPage
{
    public MainPage()
    {
        var webView = new BlazorWebView { HostPage = "wwwroot/index.html" };
        webView.RootComponents.Add(new Microsoft.AspNetCore.Components.WebView.Maui.RootComponent { Selector = "#app", ComponentType = typeof(UI.Routes) });
        Content = webView;
    }
}
