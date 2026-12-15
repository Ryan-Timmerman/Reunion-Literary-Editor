using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.UI.Model;

/// <summary>
/// The ten palette colors tags are drawn with (A.7, F-70): a universe's palette in a view, or a structure's draft palette in the
/// structure editor. Both draw tags with the same icon and picker through this.
/// </summary>
public sealed class TagColors(IEnumerable<PaletteSlot> slots)
{
    /// <summary>The palette of a draft structure: ten colors, in slot order, with no labels.</summary>
    public static TagColors FromHex(IEnumerable<string> colors) => new(colors.Select((hex, slot) => new PaletteSlot(slot, hex, null)));

    public IReadOnlyList<PaletteSlot> Slots { get; } = [.. slots];

    /// <summary>A palette slot's color as CSS; black if the slot is missing.</summary>
    public string Css(int slot) => Slots.FirstOrDefault(p => p.Slot == slot) is { } p ? CssColors.ToCss(p.ColorHex) : "#000000";

    /// <summary>The row tint for a tag (F-71): its background color, see-through; none for slot 0 ("no highlight").</summary>
    public string? Tint(Tag tag) => tag.HasHighlight ? CssColors.ToCss(Slots.FirstOrDefault(p => p.Slot == tag.Background)?.ColorHex ?? "#000000", alpha: 0x55) : null;
}
