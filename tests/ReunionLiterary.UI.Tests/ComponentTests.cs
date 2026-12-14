using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>Components rendered with bUnit, in C#.</summary>
public sealed class ComponentTests : BunitContext
{
    public ComponentTests()
    {
        // Radzen's components call into their own JavaScript; here nothing needs an answer.
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddRadzenComponents();
    }

    /// <summary>A model with only a root and a palette: enough for components that draw tags.</summary>
    private static UniverseModel PaletteModel()
    {
        var universeId = Guid.CreateVersion7();
        var rootId = Guid.CreateVersion7();
        var rootType = new NodeTypeInfo(
            Guid.CreateVersion7(), "universe", "universe", true, "Universe", "Universes", "", false, null, 0, "", null, Tag.Default, ManuscriptRole.None, false);
        var root = new NodeSnapshot(rootId, universeId, rootType.Id, null, "Saga", "", Tag.Default, "a0", false, Guid.CreateVersion7(), DateTime.UtcNow, null, Guid.Empty);
        string[] colors = ["#FFFFFF", "#FF0000", "#FF9900", "#FFFF00", "#00CC00", "#0000FF", "#9900FF", "#FF00FF", "#777777", "#000000"];
        return UniverseModel.Create(
            new UniverseSummary(universeId, rootId, "Saga", "", Guid.Empty, DateTime.UtcNow, Role: UniverseRole.Owner),
            new UniverseStructureRows([], [rootType], [], [], []),
            [root],
            [.. colors.Select((c, i) => new PaletteSlot(i, c, null))]);
    }

    [Fact]
    public void A_tag_is_drawn_as_inline_svg_with_its_palette_colors_F70()
    {
        var model = PaletteModel();

        var diamond = Render<TagIcon>(p => p.Add(c => c.Tag, new Tag(TagShape.Diamond, fill: 1, stroke: 5, background: 0)).Add(c => c.Model, model));
        var polygon = diamond.Find("svg polygon");
        Assert.Equal("#FF0000", polygon.GetAttribute("fill"));
        Assert.Equal("#0000FF", polygon.GetAttribute("stroke"));

        var circle = Render<TagIcon>(p => p.Add(c => c.Tag, new Tag(TagShape.Circle, fill: 3, stroke: 0, background: 0)).Add(c => c.Model, model));
        Assert.Equal("#FFFF00", circle.Find("svg circle").GetAttribute("fill"));
    }

    [Fact]
    public void The_blank_tag_is_left_out_of_lists_but_shown_in_the_picker_F70()
    {
        var model = PaletteModel();

        // An empty circle beside every row reads as a radio button; the space stays so rows line up.
        var inList = Render<TagIcon>(p => p.Add(c => c.Tag, new Tag(TagShape.Circle, 0, 0, background: 4)).Add(c => c.Model, model));
        Assert.Empty(inList.FindAll("svg circle, svg polygon"));
        Assert.Single(inList.FindAll("svg"));

        var inPicker = Render<TagIcon>(p => p.Add(c => c.Tag, Tag.Default).Add(c => c.Model, model).Add(c => c.ShowBlank, true));
        Assert.Equal("#FFFFFF", inPicker.Find("svg circle").GetAttribute("fill"));
    }

    [Fact]
    public void Themes_round_trip_through_their_stored_keys_and_unknown_keys_fall_back()
    {
        foreach (var theme in AppThemes.All)
        {
            Assert.Equal(theme, AppThemes.Parse(AppThemes.Key(theme)));
        }

        Assert.Equal(AppThemes.Default, AppThemes.Parse(null));
        Assert.Equal(AppThemes.Default, AppThemes.Parse("neon"));
        Assert.True(AppThemes.IsDark(AppTheme.SolarizedDark));
        Assert.False(AppThemes.IsDark(AppTheme.SolarizedLight));
    }

    [Fact]
    public void Delete_needs_two_clicks_F100()
    {
        var confirmed = 0;
        var button = Render<ConfirmButton>(p => p
            .Add(c => c.Text, "Delete Scene")
            .Add(c => c.ConfirmText, "Click again to delete")
            .Add(c => c.OnConfirm, () => confirmed++));

        button.Find("button").Click();
        Assert.Equal(0, confirmed);
        Assert.Contains("Click again to delete", button.Markup, StringComparison.Ordinal);

        button.Find("button").Click();
        Assert.Equal(1, confirmed);
        Assert.Contains("Delete Scene", button.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Moving_the_pointer_away_disarms_the_button_F100()
    {
        var confirmed = 0;
        var button = Render<ConfirmButton>(p => p.Add(c => c.Text, "Delete").Add(c => c.OnConfirm, () => confirmed++));

        button.Find("button").Click();
        button.Find("button").MouseLeave();
        button.Find("button").Click();

        Assert.Equal(0, confirmed);
    }
}
