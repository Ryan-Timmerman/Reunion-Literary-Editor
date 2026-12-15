using Bunit;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>The tag picker (F-12): every choice previews the tag as it would be with that one part changed.</summary>
public sealed class TagPickerTests : BunitContext
{
    private static readonly string[] Palette = ["#FFFFFF", "#FF0000", "#00AA00", "#0000FF", "#FFFF00", "#FF00FF", "#00FFFF", "#888888", "#444444", "#000000"];

    private IRenderedComponent<TagPicker> Open(Tag value, Action<Tag>? changed = null)
    {
        var picker = Render<TagPicker>(p => p
            .Add(c => c.Colors, TagColors.FromHex(Palette))
            .Add(c => c.Value, value)
            .Add(c => c.ValueChanged, tag => changed?.Invoke(tag)));
        picker.Find(".rl-tag-button").Click();
        return picker;
    }

    [Fact]
    public void Each_menu_shows_the_tag_with_only_that_choice_changed_F12()
    {
        var picker = Open(new Tag(TagShape.Square, 1, 2, 0));
        var sections = picker.FindAll(".rl-tag-section");
        Assert.Equal(4, sections.Count); // shape, fill, outline, background

        // Fill menu: the shape and outline stay, the fill is each palette color.
        var fills = sections[1].QuerySelectorAll(".rl-swatch");
        Assert.Equal(10, fills.Length);
        Assert.All(fills.Select((swatch, slot) => (swatch, slot)), x =>
        {
            var shape = x.swatch.QuerySelector("polygon")!;
            Assert.Equal(Palette[x.slot], shape.GetAttribute("fill"), ignoreCase: true);
            Assert.Equal(Palette[2], shape.GetAttribute("stroke"), ignoreCase: true);
        });

        // Background menu: the tag stays and each swatch carries that background's tint (none for slot 0).
        var backgrounds = sections[3].QuerySelectorAll(".rl-swatch");
        Assert.DoesNotContain("linear-gradient", backgrounds[0].GetAttribute("style") ?? "", StringComparison.Ordinal);
        Assert.Contains("linear-gradient", backgrounds[1].GetAttribute("style"), StringComparison.Ordinal);
        Assert.Equal(Palette[1], backgrounds[1].QuerySelector("polygon")!.GetAttribute("fill"), ignoreCase: true);
    }

    [Fact]
    public void Picking_a_swatch_changes_only_that_part_F12()
    {
        Tag? picked = null;
        var picker = Open(new Tag(TagShape.Square, 1, 2, 3), t => picked = t);

        picker.FindAll(".rl-tag-section")[2].QuerySelectorAll(".rl-swatch")[7].Click(); // outline slot 7

        Assert.Equal(new Tag(TagShape.Square, 1, 7, 3), picked);
    }
}
