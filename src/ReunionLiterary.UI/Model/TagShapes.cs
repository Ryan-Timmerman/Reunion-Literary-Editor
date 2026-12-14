using ReunionLiterary.Core.Tags;

namespace ReunionLiterary.UI.Model;

/// <summary>The SVG outline of each tag shape (A.7) in a 16×16 box, drawn inline by <c>TagIcon</c> (no image files).</summary>
public static class TagShapes
{
    /// <summary>Polygon points for <paramref name="shape"/>, or null for the circle (drawn as a circle).</summary>
    public static string? Points(TagShape shape) => shape switch
    {
        TagShape.Circle => null,
        TagShape.Square => "2,2 14,2 14,14 2,14",
        TagShape.Diamond => "8,1 15,8 8,15 1,8",
        TagShape.TriangleUp => "8,2 14,14 2,14",
        TagShape.TriangleDown => "2,2 14,2 8,14",
        TagShape.TriangleRight => "2,2 14,8 2,14",
        TagShape.TriangleLeft => "14,2 2,8 14,14",
        TagShape.RightTriangleBottomLeft => "2,2 2,14 14,14",
        TagShape.RightTriangleBottomRight => "14,2 14,14 2,14",
        TagShape.RightTriangleTopLeft => "2,2 14,2 2,14",
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown tag shape."),
    };

    /// <summary>Every shape, in their stored order, for the tag picker.</summary>
    public static IReadOnlyList<TagShape> All { get; } = Enum.GetValues<TagShape>();

    /// <summary>A readable name for the picker ("Triangle up").</summary>
    public static string Name(TagShape shape) => shape switch
    {
        TagShape.Circle => "Circle",
        TagShape.Square => "Square",
        TagShape.Diamond => "Diamond",
        TagShape.TriangleUp => "Triangle up",
        TagShape.TriangleDown => "Triangle down",
        TagShape.TriangleRight => "Triangle right",
        TagShape.TriangleLeft => "Triangle left",
        TagShape.RightTriangleBottomLeft => "Corner bottom left",
        TagShape.RightTriangleBottomRight => "Corner bottom right",
        TagShape.RightTriangleTopLeft => "Corner top left",
        _ => shape.ToString(),
    };
}
