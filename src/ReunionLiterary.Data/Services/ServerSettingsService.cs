using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>The known server settings (A.2 <c>ServerSettings</c>).</summary>
public static class ServerSettingKeys
{
    /// <summary>Whether universes can be shared with everyone on the server (W-03.5). Default true.</summary>
    public const string AllowEveryoneSharing = "AllowEveryoneSharing";

    /// <summary>Whether an external sign-in may create an account for anyone from the configured provider (W-01.3). Default false.</summary>
    public const string AllowExternalAutoProvisioning = "AllowExternalAutoProvisioning";

    /// <summary>
    /// Whether universes can be made Global: readable by anyone, without signing in. Default false, and it also switches the anonymous
    /// guest access itself on or off, so turning it off closes the public door at once.
    /// </summary>
    public const string AllowGlobalSharing = "AllowGlobalSharing";

    /// <summary>
    /// Whether agents may use the server at all (W-14.3). Default false. Off means no agent access anywhere, at once, whatever each
    /// universe's own approval says.
    /// </summary>
    public const string AllowAgentAccess = "AllowAgentAccess";

    /// <summary>How many calls a minute one agent token may make (W-14.8). A number.</summary>
    public const string AgentCallsPerMinute = "AgentCallsPerMinute";

    /// <summary>The most items one agent call returns (W-14.8). A number.</summary>
    public const string AgentMaxItems = "AgentMaxItems";

    /// <summary>The default for a key nobody has set.</summary>
    public static bool Default(string key) => key == AllowEveryoneSharing;

    /// <summary>The default for a number key nobody has set.</summary>
    public static int DefaultNumber(string key) => key switch
    {
        AgentCallsPerMinute => 60,
        AgentMaxItems => 200,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Not a number setting."),
    };

    /// <summary>Whether the key is one of the server's yes/no settings.</summary>
    public static bool IsKnown(string key) => key is AllowEveryoneSharing or AllowExternalAutoProvisioning or AllowGlobalSharing or AllowAgentAccess;

    /// <summary>Whether the key is one of the server's number settings.</summary>
    public static bool IsKnownNumber(string key) => key is AgentCallsPerMinute or AgentMaxItems;
}

/// <summary>Reads and changes the server's settings (versioned, so changes are audited). Only administrators change them.</summary>
public sealed class ServerSettingsService(DataServiceDependencies deps) : AccessServiceBase(deps)
{
    /// <summary>A boolean setting; the key's default if it was never set.</summary>
    public async Task<bool> GetBoolAsync(string key, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await GetBoolAsync(db, key, ct).ConfigureAwait(false);
    }

    internal static async Task<bool> GetBoolAsync(ReunionDbContext db, string key, CancellationToken ct)
    {
        var value = await db.Set<ServerSetting>().AsNoTracking().Current().Where(s => s.Key == key)
            .Select(s => s.Value).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return value is null ? ServerSettingKeys.Default(key) : value == "true";
    }

    /// <summary>A number setting; the key's default if it was never set.</summary>
    public async Task<int> GetNumberAsync(string key, CancellationToken ct = default)
    {
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await GetNumberAsync(db, key, ct).ConfigureAwait(false);
    }

    internal static async Task<int> GetNumberAsync(ReunionDbContext db, string key, CancellationToken ct)
    {
        var value = await db.Set<ServerSetting>().AsNoTracking().Current().Where(s => s.Key == key)
            .Select(s => s.Value).SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? number
            : ServerSettingKeys.DefaultNumber(key);
    }

    /// <summary>Sets a number setting (administrators only): 1 to 100,000.</summary>
    public Task SetNumberAsync(string key, int value, CancellationToken ct = default)
    {
        if (!ServerSettingKeys.IsKnownNumber(key))
        {
            throw new DataException(DataErrorCode.Invalid, $"There is no number setting called {key}.");
        }

        if (value is < 1 or > 100_000)
        {
            throw new DataException(DataErrorCode.Invalid, "The number must be between 1 and 100,000.");
        }

        return SetAsync(key, value.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
    }

    /// <summary>Sets a boolean setting (administrators only).</summary>
    public Task SetBoolAsync(string key, bool value, CancellationToken ct = default)
    {
        if (!ServerSettingKeys.IsKnown(key))
        {
            throw new DataException(DataErrorCode.Invalid, $"There is no server setting called {key}.");
        }

        return SetAsync(key, value ? "true" : "false", ct);
    }

    private async Task SetAsync(string key, string text, CancellationToken ct)
    {
        RequireAdmin();
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var existing = await db.Set<ServerSetting>().AsNoTracking().Current().SingleOrDefaultAsync(s => s.Key == key, ct).ConfigureAwait(false);
        if (existing?.Value == text)
        {
            return;
        }

        var now = WriteTime(existing is null ? [] : [existing.ValidFrom]);
        if (existing is not null)
        {
            await CloseAsync(db.Set<ServerSetting>(), existing.Id, now, ct).ConfigureAwait(false);
        }

        db.Set<ServerSetting>().Add(new ServerSetting { Id = NewId(), Key = key, Value = text, ValidFrom = now, EditedBy = UserId });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }
}
