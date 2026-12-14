using System.Data.Common;
using Microsoft.Data.Sqlite;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Services;

/// <summary>
/// How pages write: one place that turns every expected failure into a sentence for the user, and that doesn't
/// start a write while an import holds a single-writer (SQLite) database, so the app never sits frozen on the
/// database lock. Messages never contain content (A.13 rule 8).
/// </summary>
public sealed class UiWrites(ImportJobs jobs, PreferenceService preferences)
{
    /// <summary>Shown when changes have to wait for an import.</summary>
    public const string PausedMessage = "An import is running. Changes can be made again when it finishes.";

    /// <summary>Shown when the database stayed locked by another program (e.g. <c>reunion import</c>) or connection.</summary>
    public const string BusyMessage = "The database is busy with another change, such as an import. Try again in a moment.";

    /// <summary>Whether writes must wait for a running import.</summary>
    public bool Paused => jobs.WritesPaused;

    /// <summary>Runs <paramref name="write"/>; null if it worked, otherwise what to tell the user.</summary>
    public async Task<string?> RunAsync(Func<Task> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        if (Paused)
        {
            return PausedMessage;
        }

        try
        {
            await write();
            return null;
        }
        catch (Exception ex) when (MessageFor(ex) is { } message)
        {
            return message;
        }
    }

    /// <summary>The user's sentence for an expected failure, or null for a bug (which should surface as one).</summary>
    public static string? MessageFor(Exception ex) => ex switch
    {
        DataException data => data.Message,
        UniverseAccessDeniedException => "You don't have the role this needs.",
        SqliteException { SqliteErrorCode: 5 or 6 } => BusyMessage, // SQLITE_BUSY, SQLITE_LOCKED
        _ => null,
    };

    /// <summary>
    /// Saves a preference if it can (UI state such as the last view): skipped while writes are paused, and a
    /// failure is ignored, because losing a "last selected" never matters as much as the page working.
    /// </summary>
    public async Task<bool> TrySetPreferenceAsync(string key, string? value)
    {
        if (Paused)
        {
            return false;
        }

        try
        {
            await preferences.SetAsync(key, value);
            return true;
        }
        catch (Exception ex) when (ex is DbException or DataException)
        {
            return false;
        }
    }

    /// <summary>Reads a preference; null if there's none or it can't be read right now.</summary>
    public async Task<string?> TryGetPreferenceAsync(string key)
    {
        try
        {
            return await preferences.GetAsync(key);
        }
        catch (Exception ex) when (ex is DbException or DataException)
        {
            return null;
        }
    }
}
