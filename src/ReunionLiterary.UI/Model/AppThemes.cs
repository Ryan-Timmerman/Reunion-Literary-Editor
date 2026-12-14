namespace ReunionLiterary.UI.Model;

/// <summary>The app's color themes (UI layout decisions). Each is a class on the page plus one of Radzen's Material stylesheets.</summary>
public enum AppTheme
{
    Light,
    Dark,
    SolarizedLight,
    SolarizedDark,
}

/// <summary>Names, stored keys and CSS for <see cref="AppTheme"/>.</summary>
public static class AppThemes
{
    /// <summary>The theme before the user picks one: TRWEdit3 used Solarized Light's background.</summary>
    public const AppTheme Default = AppTheme.SolarizedLight;

    public static IReadOnlyList<AppTheme> All { get; } = Enum.GetValues<AppTheme>();

    public static string Label(AppTheme theme) => theme switch
    {
        AppTheme.Light => "Light",
        AppTheme.Dark => "Dark",
        AppTheme.SolarizedLight => "Solarized light",
        AppTheme.SolarizedDark => "Solarized dark",
        _ => theme.ToString(),
    };

    /// <summary>The value stored in the user's preferences, and the end of the CSS class.</summary>
    public static string Key(AppTheme theme) => theme switch
    {
        AppTheme.Light => "light",
        AppTheme.Dark => "dark",
        AppTheme.SolarizedLight => "solarized-light",
        AppTheme.SolarizedDark => "solarized-dark",
        _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, "Unknown theme."),
    };

    /// <summary>A stored key as a theme; anything unknown is the default.</summary>
    public static AppTheme Parse(string? key) => All.FirstOrDefault(t => Key(t) == key, Default);

    /// <summary>Whether Radzen's dark stylesheet goes with the theme.</summary>
    public static bool IsDark(AppTheme theme) => theme is AppTheme.Dark or AppTheme.SolarizedDark;

    /// <summary>The class <c>reunion.css</c> keys the theme's colors on.</summary>
    public static string CssClass(AppTheme theme) => $"rl-theme-{Key(theme)}";
}
