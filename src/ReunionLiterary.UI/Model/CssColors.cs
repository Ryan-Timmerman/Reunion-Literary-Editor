using System.Globalization;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// Stored colors are <c>#RRGGBB</c> or WPF's <c>#AARRGGBB</c> (A.2); CSS wants <c>#RRGGBB</c> or <c>#RRGGBBAA</c>.
/// </summary>
public static class CssColors
{
    /// <summary>A stored color as CSS, optionally with <paramref name="alpha"/> (0–255) in place of its own.</summary>
    public static string ToCss(string stored, int? alpha = null)
    {
        ArgumentNullException.ThrowIfNull(stored);
        var hex = stored.TrimStart('#');
        if (!hex.All(char.IsAsciiHexDigit))
        {
            return "transparent";
        }

        string rgb;
        int a;
        switch (hex.Length)
        {
            case 6:
                rgb = hex;
                a = 0xFF;
                break;
            case 8:
                rgb = hex[2..];
                a = int.Parse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                break;
            default:
                return "transparent";
        }

        a = alpha ?? a;
        return a == 0xFF ? $"#{rgb.ToUpperInvariant()}" : $"#{rgb.ToUpperInvariant()}{a:X2}";
    }

    /// <summary>Whether text on <paramref name="stored"/> should be dark (the color is light).</summary>
    public static bool IsLight(string stored)
    {
        var css = ToCss(stored, 0xFF).TrimStart('#');
        if (css.Length != 6)
        {
            return true;
        }

        var r = int.Parse(css[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = int.Parse(css[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = int.Parse(css[4..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (0.299 * r) + (0.587 * g) + (0.114 * b) > 150;
    }
}
