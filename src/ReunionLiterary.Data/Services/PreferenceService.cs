using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Time;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>
/// The known <c>UserPreferences</c> keys (A.2, UI layout decisions). Universe and node IDs are written
/// in the Guid "D" format, so a universe's keys can be found and removed when it's deleted (A.4).
/// </summary>
public static class PreferenceKeys
{
    /// <summary>The universe the Continue button returns to (F-03).</summary>
    public const string LastUniverseId = "LastUniverseId";

    /// <summary>The color theme the user picked (the UI's theme key).</summary>
    public const string Theme = "UiTheme";

    /// <summary>The time zone the user reads times in (an IANA name such as "America/New_York"); unset means the browser's or the device's own.</summary>
    public const string TimeZone = "TimeZone";

    /// <summary>The key of the view last open in a universe.</summary>
    public static string LastView(Guid universeId) => $"LastView:{universeId:D}";

    /// <summary>The node last selected in a view (its ID).</summary>
    public static string LastSelection(Guid universeId, string viewKey) => $"{LastSelectionPrefix(universeId)}{viewKey}";

    /// <summary>The start of every <see cref="LastSelection"/> key of a universe.</summary>
    public static string LastSelectionPrefix(Guid universeId) => $"LastSelection:{universeId:D}:";

    /// <summary>The targets checked in a view's reference filter (F-23): node IDs, comma-separated.</summary>
    public static string BookFilter(Guid universeId) => $"BookFilter:{universeId:D}";

    /// <summary>Writes node IDs for <see cref="BookFilter"/>.</summary>
    public static string FormatIds(IEnumerable<Guid> ids) => string.Join(',', ids.Select(id => id.ToString("D")));

    /// <summary>Reads node IDs written by <see cref="FormatIds"/>, skipping anything that isn't one.</summary>
    public static IReadOnlyList<Guid> ParseIds(string? value) =>
        string.IsNullOrEmpty(value)
            ? []
            : [.. value.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty)];
}

/// <summary>
/// The current user's preferences (A.2 <c>UserPreferences</c>): not versioned, not part of any universe.
/// Values are UI state such as the last universe, view and selection, never content.
/// </summary>
public sealed class PreferenceService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>The value of <paramref name="key"/>, or null.</summary>
    public async Task<string?> GetAsync(string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var userId = UserId;
        return await db.UserPreferences.AsNoTracking().Where(p => p.UserId == userId && p.Key == key)
            .Select(p => p.Value).SingleOrDefaultAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Sets <paramref name="key"/> to <paramref name="value"/>; null removes it.</summary>
    public async Task SetAsync(string key, string? value, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (Deps.User.IsGuest)
        {
            return; // the guest is every visitor at once: nothing personal is saved for it
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var userId = UserId;
        if (value is null)
        {
            await db.UserPreferences.Where(p => p.UserId == userId && p.Key == key).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return;
        }

        DataException.EnsureStorable(value);
        var now = UtcTime.Now(Deps.Clock);
        var updated = await db.UserPreferences.Where(p => p.UserId == userId && p.Key == key)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Value, value).SetProperty(p => p.UpdatedAt, now), ct).ConfigureAwait(false);
        if (updated == 0)
        {
            db.UserPreferences.Add(new UserPreference { Id = NewId(), UserId = userId, Key = key, Value = value, UpdatedAt = now });
            try
            {
                await db.SaveChangesAsync(ct).ConfigureAwait(false);
            }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                // Another tab of the same user added it first; the last write wins, as for any preference.
                await using var retry = await OpenAsync(ct).ConfigureAwait(false);
                await retry.UserPreferences.Where(p => p.UserId == userId && p.Key == key)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Value, value).SetProperty(p => p.UpdatedAt, now), ct).ConfigureAwait(false);
            }
        }
    }
}
