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

    /// <summary>The default for a key nobody has set.</summary>
    public static bool Default(string key) => key == AllowEveryoneSharing;

    /// <summary>Whether the key is one the server knows.</summary>
    public static bool IsKnown(string key) => key is AllowEveryoneSharing or AllowExternalAutoProvisioning or AllowGlobalSharing;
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

    /// <summary>Sets a boolean setting (administrators only).</summary>
    public async Task SetBoolAsync(string key, bool value, CancellationToken ct = default)
    {
        RequireAdmin();
        if (!ServerSettingKeys.IsKnown(key))
        {
            throw new DataException(DataErrorCode.Invalid, $"There is no server setting called {key}.");
        }

        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var existing = await db.Set<ServerSetting>().AsNoTracking().Current().SingleOrDefaultAsync(s => s.Key == key, ct).ConfigureAwait(false);
        var text = value ? "true" : "false";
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
