using System.Text;

namespace ReunionLiterary.Core.Text;

/// <summary>Writing CSV files (F-18.2, F-81): RFC 4180 quoting, and a guard so a spreadsheet doesn't run a name as a formula.</summary>
public static class Csv
{
    /// <summary>
    /// One text cell. It is quoted when it holds a comma, quote or line break (quotes doubled). A name that starts with
    /// <c>=</c>, <c>+</c>, <c>-</c> or <c>@</c> gets a leading apostrophe, because Excel and others would run it as a formula
    /// (a universe is shared, so a name isn't trusted); numbers are written with <see cref="Number"/> and are never touched.
    /// </summary>
    public static string Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    /// <summary>A whole number, in the invariant culture.</summary>
    public static string Number(long value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The lines joined with CRLF as RFC 4180 says, each already made of cells from <see cref="Text"/> and <see cref="Number"/>.</summary>
    public static string Lines(IEnumerable<IEnumerable<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var csv = new StringBuilder();
        foreach (var row in rows)
        {
            csv.AppendJoin(',', row).Append("\r\n");
        }

        return csv.ToString();
    }
}
