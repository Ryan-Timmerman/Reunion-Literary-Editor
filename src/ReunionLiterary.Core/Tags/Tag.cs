using System.Text.Json.Serialization;

namespace ReunionLiterary.Core.Tags;

/// <summary>Tag shapes (A.7). Values are stored, so never renumber them.</summary>
public enum TagShape
{
    Circle = 0,
    Square = 1,
    Diamond = 2,
    TriangleUp = 3,
    TriangleDown = 4,
    TriangleRight = 5,
    TriangleLeft = 6,
    /// <summary>Right triangle with the right angle at the bottom left.</summary>
    RightTriangleBottomLeft = 7,
    /// <summary>Right triangle with the right angle at the bottom right.</summary>
    RightTriangleBottomRight = 8,
    /// <summary>Right triangle with the right angle at the top left.</summary>
    RightTriangleTopLeft = 9,
}

/// <summary>
/// A node's tag (A.7, R-15): a shape plus three colors, each color a slot (0–9) in the
/// universe's <c>TagPalette</c>. Background slot 0 (white by default) means "no highlight".
/// </summary>
public readonly record struct Tag
{
    /// <summary>The number of palette slots and of shapes.</summary>
    public const int SlotCount = 10;

    /// <summary>The default tag: circle, all colors slot 0.</summary>
    public static readonly Tag Default = new(TagShape.Circle, 0, 0, 0);

    [JsonConstructor]
    public Tag(TagShape shape, int fill, int stroke, int background)
    {
        if (!Enum.IsDefined(shape))
        {
            throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown tag shape.");
        }

        Shape = shape;
        Fill = CheckSlot(fill, nameof(fill));
        Stroke = CheckSlot(stroke, nameof(stroke));
        Background = CheckSlot(background, nameof(background));
    }

    public TagShape Shape { get; }

    /// <summary>Palette slot of the shape's fill color.</summary>
    public int Fill { get; }

    /// <summary>Palette slot of the shape's 2px outline.</summary>
    public int Stroke { get; }

    /// <summary>Palette slot of the background; rows and labels are tinted with it.</summary>
    public int Background { get; }

    /// <summary>True when the background is slot 0, which means "no highlight".</summary>
    public bool HasHighlight => Background != 0;

    /// <summary>
    /// Decodes TRWEdit3's four-digit tag integer (B.4 step 4): <c>fill = tag % 10</c>,
    /// <c>stroke = (tag / 10) % 10</c>, <c>shape = (tag / 100) % 10</c>, <c>background = (tag / 1000) % 10</c>.
    /// </summary>
    public static Tag FromLegacy(int legacy)
    {
        if (legacy < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(legacy), legacy, "Legacy tags are never negative.");
        }

        return new Tag(
            shape: (TagShape)(legacy / 100 % 10),
            fill: legacy % 10,
            stroke: legacy / 10 % 10,
            background: legacy / 1000 % 10);
    }

    /// <summary>Encodes back to TRWEdit3's integer form (the inverse of <see cref="FromLegacy"/>).</summary>
    public int ToLegacy() => Fill + (Stroke * 10) + ((int)Shape * 100) + (Background * 1000);

    private static int CheckSlot(int slot, string name) =>
        slot is >= 0 and < SlotCount ? slot : throw new ArgumentOutOfRangeException(name, slot, "Tag colors are palette slots 0-9.");
}
