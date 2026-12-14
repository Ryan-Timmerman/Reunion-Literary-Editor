namespace ReunionLiterary.Host.Maui.WinUI;

/// <summary>The Windows entry point.</summary>
public partial class App : MauiWinUIApplication
{
    public App()
    {
        InitializeComponent();
    }

    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
