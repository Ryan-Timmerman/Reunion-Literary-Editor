using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Entities;

namespace ReunionLiterary.Data.Services;

/// <summary>Universe settings and the tag palette (A.4 "Change setting / palette slot"). Both are versioned.</summary>
public sealed partial class SettingsService(DataServiceDependencies deps) : DataServiceBase(deps)
{
    /// <summary>The universe's settings at <paramref name="at"/> (or current); keys are listed in A.9.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetSettingsAsync(Guid universeId, DateTime? at = null, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        return await db.UniverseSettings.AsNoTracking().AsOf(at).Where(s => s.UniverseId == universeId)
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct).ConfigureAwait(false);
    }

    /// <summary>Sets a setting (Manager role): closes the current value and inserts the new one.</summary>
    public async Task SetSettingAsync(Guid universeId, string key, string value, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(value);
        if (!UniverseSettingKeys.TryValidate(key, value, out var error))
        {
            throw new DataException(DataErrorCode.Invalid, error!);
        }

        await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var current = await db.UniverseSettings.AsNoTracking().Current().SingleOrDefaultAsync(s => s.UniverseId == universeId && s.Key == key, ct).ConfigureAwait(false);
        if (current?.Value == value)
        {
            return;
        }

        var now = WriteTime(current is null ? [] : [current.ValidFrom]);
        if (current is not null)
        {
            await CloseAsync(db.UniverseSettings, current.Id, now, ct).ConfigureAwait(false);
        }

        db.UniverseSettings.Add(new UniverseSetting { Id = NewId(), UniverseId = universeId, Key = key, Value = value, ValidFrom = now, EditedBy = UserId });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The tag palette at <paramref name="at"/> (or current), by slot.</summary>
    public async Task<IReadOnlyList<PaletteSlot>> GetPaletteAsync(Guid universeId, DateTime? at = null, CancellationToken ct = default)
    {
        await EnsureAsync(universeId, UniverseRole.Viewer, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        var rows = await db.TagPalette.AsNoTracking().AsOf(at).Where(p => p.UniverseId == universeId).ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.OrderBy(p => p.Slot).Select(p => new PaletteSlot(p.Slot, p.ColorHex, p.Label))];
    }

    /// <summary>Changes one palette slot's color and label (Manager role, F-72).</summary>
    public async Task SetPaletteSlotAsync(Guid universeId, int slot, string colorHex, string? label, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slot);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slot, Tag.SlotCount);
        ArgumentNullException.ThrowIfNull(colorHex);
        if (!ColorPattern().IsMatch(colorHex))
        {
            throw new DataException(DataErrorCode.Invalid, $"'{colorHex}' isn't a #RRGGBB or #AARRGGBB color.");
        }

        await EnsureAsync(universeId, UniverseRole.Manager, ct).ConfigureAwait(false);
        await using var db = await OpenAsync(ct).ConfigureAwait(false);
        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        var current = await db.TagPalette.AsNoTracking().Current().SingleOrDefaultAsync(p => p.UniverseId == universeId && p.Slot == slot, ct).ConfigureAwait(false);
        if (current is not null && current.ColorHex == colorHex && current.Label == label)
        {
            return;
        }

        var now = WriteTime(current is null ? [] : [current.ValidFrom]);
        if (current is not null)
        {
            await CloseAsync(db.TagPalette, current.Id, now, ct).ConfigureAwait(false);
        }

        db.TagPalette.Add(new TagPaletteEntry { Id = NewId(), UniverseId = universeId, Slot = slot, ColorHex = colorHex, Label = label, ValidFrom = now, EditedBy = UserId });
        await SaveAsync(db, ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex ColorPattern();
}
