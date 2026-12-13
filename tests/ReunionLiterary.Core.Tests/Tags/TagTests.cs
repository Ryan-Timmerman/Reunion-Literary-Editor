using ReunionLiterary.Core.Tags;

namespace ReunionLiterary.Core.Tests.Tags;

public class TagTests
{
    [Theory]
    // legacy, shape, fill, stroke, background (B.4 step 4: fill = d0, stroke = d1, shape = d2, background = d3)
    [InlineData(0, TagShape.Circle, 0, 0, 0)]
    [InlineData(1234, TagShape.Diamond, 4, 3, 1)]
    [InlineData(9999, TagShape.RightTriangleTopLeft, 9, 9, 9)]
    [InlineData(105, TagShape.Square, 5, 0, 0)]
    [InlineData(7000, TagShape.Circle, 0, 0, 7)]
    public void FromLegacy_decodes_the_four_digits(int legacy, TagShape shape, int fill, int stroke, int background)
    {
        var tag = Tag.FromLegacy(legacy);
        Assert.Equal(new Tag(shape, fill, stroke, background), tag);
        Assert.Equal(legacy, tag.ToLegacy());
    }

    [Fact]
    public void Every_four_digit_value_round_trips()
    {
        for (var legacy = 0; legacy < 10000; legacy++)
        {
            Assert.Equal(legacy, Tag.FromLegacy(legacy).ToLegacy());
        }
    }

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(0, 10, 0)]
    [InlineData(0, 0, 12)]
    public void Slots_outside_0_to_9_are_rejected(int fill, int stroke, int background) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Tag(TagShape.Circle, fill, stroke, background));

    [Fact]
    public void Unknown_shapes_and_negative_legacy_values_are_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Tag((TagShape)10, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Tag.FromLegacy(-5));
    }

    [Fact]
    public void Background_zero_means_no_highlight()
    {
        Assert.False(Tag.Default.HasHighlight);
        Assert.Equal(Tag.Default, default);
        Assert.True(new Tag(TagShape.Circle, 0, 0, 3).HasHighlight);
    }
}
