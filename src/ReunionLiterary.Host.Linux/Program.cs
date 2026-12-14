using System.Runtime.Versioning;
using Microsoft.AspNetCore.Components.WebView.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.BlazorWebView;
using Microsoft.Maui.Platforms.Linux.Gtk4.Essentials.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Hosting;
using Microsoft.Maui.Platforms.Linux.Gtk4.Platform;
using ReunionLiterary.UI.Hosting;

[assembly: SupportedOSPlatform("linux")]

namespace ReunionLiterary.Host.Linux;

/// <summary>The Linux entry point (MAUI's GTK4 backend).</summary>
public sealed class Program : GtkMauiApplication
{
    /// <summary>
    /// The database file: <c>~/.local/share/net.reunionliterary.editor/reunion.db</c> (XDG data home). The GTK4
    /// backend doesn't implement MAUI's <c>FileSystem.AppDataDirectory</c>, so .NET's own folder is used.
    /// </summary>
    public static string DatabasePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "net.reunionliterary.editor",
        "reunion.db");

    public static void Main(string[] args) => new Program().Run(args);

    protected override MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder().UseMauiAppLinuxGtk4<App>();
        builder.AddLinuxGtk4Essentials();
        builder.Services.AddLinuxGtk4BlazorWebView();

        builder.Services.AddReunionLocalApp(DatabasePath);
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
