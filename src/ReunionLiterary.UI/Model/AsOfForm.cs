using System.Globalization;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The time-travel page's state (F-108, F-103), all of it in the address so a past state can be bookmarked, refreshed and opened in a tab:
/// <c>universe/{id}/as-of?at=2026-12-14T20:29:39.123456Z&amp;view=textLibrary&amp;node=…</c>. <see cref="At"/> is UTC.
/// </summary>
/// <param name="At">The moment to show, UTC; null means "the latest change".</param>
/// <param name="ViewKey">The view whose outline is shown; null means the first.</param>
/// <param name="NodeId">The selected item.</param>
public sealed record AsOfForm(DateTime? At, string? ViewKey, Guid? NodeId)
{
    private const string AtFormat = "yyyy-MM-ddTHH:mm:ss.FFFFFFFK";
    private const string LocalInputFormat = "yyyy-MM-ddTHH:mm";

    /// <summary>The form an address describes. Anything unreadable (a bad date) is ignored.</summary>
    public static AsOfForm FromQuery(string? at, string? view, Guid? node) =>
        new(ParseAt(at), string.IsNullOrWhiteSpace(view) ? null : view, node);

    private static DateTime? ParseAt(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
            : null;

    /// <summary>Whether an address relative to the app (with or without a query) is this page, which only ever shows a past state (F-108.4).</summary>
    public static bool IsAsOfPath(string relativeAddress)
    {
        ArgumentNullException.ThrowIfNull(relativeAddress);
        var path = relativeAddress.Split('?', '#')[0].Trim('/').Split('/');
        return path.Length == 3 && path[0] == "universe" && path[2] == "as-of";
    }

    /// <summary>The page's address for this form (relative to the app).</summary>
    public string ToUrl(Guid universeId)
    {
        var parts = new List<string>();
        if (At is { } at)
        {
            parts.Add("at=" + Uri.EscapeDataString(DateTime.SpecifyKind(at, DateTimeKind.Utc).ToString(AtFormat, CultureInfo.InvariantCulture)));
        }

        if (ViewKey is not null)
        {
            parts.Add("view=" + Uri.EscapeDataString(ViewKey));
        }

        if (NodeId is { } node)
        {
            parts.Add($"node={node:D}");
        }

        return $"universe/{universeId:D}/as-of" + (parts.Count == 0 ? "" : "?" + string.Join('&', parts));
    }

    /// <summary>The same view and item at another time.</summary>
    public AsOfForm WithAt(DateTime at) => this with { At = at };

    /// <summary>Another view; the selected item belongs to the old one, so it's cleared.</summary>
    public AsOfForm WithView(string viewKey) => this with { ViewKey = viewKey, NodeId = null };

    /// <summary>Another item in the same view and time.</summary>
    public AsOfForm WithNode(Guid? nodeId) => this with { NodeId = nodeId };

    /// <summary>What a <c>datetime-local</c> box shows for a UTC time: the viewer's clock to the minute ("2026-12-14T14:03").</summary>
    public static string ToLocalInput(DateTime utc, TimeZoneInfo zone)
    {
        var utcTime = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return (ViewerTimeZones.FromUtc(utcTime, zone) ?? utcTime).ToString(LocalInputFormat, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The UTC time a <c>datetime-local</c> box means: the <em>end</em> of that minute on the viewer's clock, so choosing 14:03 shows everything
    /// saved during 14:03. Null if the text isn't a date and time.
    /// </summary>
    public static DateTime? FromLocalInput(string? text, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (!DateTime.TryParseExact(text, LocalInputFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) || local >= DateTime.MaxValue.AddMinutes(-1))
        {
            return null;
        }

        // A time the clocks skipped moves forward to the next valid one and a time they showed twice means the later one (ViewerTimeZones.ToUtc).
        return ViewerTimeZones.ToUtc(local.AddMinutes(1).AddTicks(-1), zone);
    }
}
