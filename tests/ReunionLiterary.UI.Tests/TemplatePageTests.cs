using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The template pages and the structure editor they host (F-110.3, F-111.3-F-111.5) with bUnit, on a real local database.</summary>
public sealed class TemplatePageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();

    public TemplatePageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync() => await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private TemplateService Templates => Services.GetRequiredService<TemplateService>();

    [Fact]
    public void The_list_shows_the_built_in_templates_and_offers_no_archive_for_them()
    {
        var page = Render<TemplatesPage>();

        var rows = page.FindAll("tr[data-template]");
        Assert.Equal(["Blank", "History and Politics", "TRWEdit3 Classic"], rows.Select(r => r.GetAttribute("data-template")));
        Assert.All(rows, r => Assert.DoesNotContain("Archive", r.TextContent, StringComparison.Ordinal));
        Assert.All(rows, r => Assert.Contains("Duplicate", r.TextContent, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_new_template_starts_as_a_copy_and_opens_in_the_editor()
    {
        var page = Render<TemplatesPage>();

        page.Find("input[placeholder='Family history']").Change("Family history");
        page.FindAll("button").Single(b => b.TextContent.Contains("Create and edit", StringComparison.Ordinal)).Click();

        var created = (await Templates.ListAllAsync()).Single(t => t.Name == "Family history");
        Assert.False(created.IsBuiltIn);
        Assert.EndsWith($"admin/templates/{created.Id:D}", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
        Assert.Equal(StructureJson.Serialize(BuiltInTemplates.Blank.Structure), StructureJson.Serialize(created.Structure));
    }

    [Fact]
    public async Task A_built_in_template_is_shown_read_only_with_a_duplicate_button_F111_4()
    {
        var page = Render<TemplatePage>(p => p.Add(c => c.TemplateId, BuiltInTemplates.TrwEdit3ClassicId));

        Assert.NotNull(page.Find("fieldset.rl-fieldset[disabled]"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Contains("Save", StringComparison.Ordinal));
        Assert.Contains(page.FindAll("button"), b => b.TextContent.Contains("Duplicate", StringComparison.Ordinal));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Changes_in_the_editor_are_saved_to_the_template_and_problems_block_saving_F111_5()
    {
        var copy = await Templates.DuplicateAsync(BuiltInTemplates.BlankId, "Mine");
        var page = Render<TemplatePage>(p => p.Add(c => c.TemplateId, copy.Id));
        Assert.True(Button(page, "Save").HasAttribute("disabled")); // nothing changed yet

        // A new view is a valid change, so Save wakes up and writes it.
        page.Find("input[aria-label='New view name']").Input("Family Timeline");
        page.FindAll("button").Single(b => b.TextContent.Contains("Add view", StringComparison.Ordinal)).Click();
        Assert.False(Button(page, "Save").HasAttribute("disabled"));
        Button(page, "Save").Click();

        page.WaitForAssertion(() => Assert.Contains("Saved.", page.Markup, StringComparison.Ordinal));
        Assert.Contains((await Templates.GetAsync(copy.Id)).Structure.Views, v => v.Key == "familyTimeline" && v.Name == "Family Timeline");

        // A type nobody can reach is a problem, and it is listed and blocks Save.
        page.FindAll("[role=tab]").Single(t => t.TextContent == "Types").Click();
        page.Find("input[aria-label='New type name']").Input("Orphan");
        page.FindAll("button").Single(b => b.TextContent.Contains("Add type", StringComparison.Ordinal)).Click();

        Assert.Contains("orphan", page.Find(".rl-issues").TextContent, StringComparison.Ordinal);
        Assert.True(Button(page, "Save").HasAttribute("disabled"));
        Assert.DoesNotContain((await Templates.GetAsync(copy.Id)).Structure.NodeTypes, t => t.Key == "orphan");
    }

    [Fact]
    public async Task Saving_from_an_out_of_date_copy_tells_the_user_instead_of_overwriting_A12()
    {
        var copy = await Templates.DuplicateAsync(BuiltInTemplates.BlankId, "Mine");
        var page = Render<TemplatePage>(p => p.Add(c => c.TemplateId, copy.Id));
        await Templates.UpdateAsync(copy.Id, "Mine", "changed elsewhere", copy.Structure, copy.UpdatedAt);

        page.Find("input[aria-label='New view name']").Input("Other");
        page.FindAll("button").Single(b => b.TextContent.Contains("Add view", StringComparison.Ordinal)).Click();
        Button(page, "Save").Click();

        page.WaitForAssertion(() => Assert.Contains("Someone else changed this template", page.Markup, StringComparison.Ordinal));
        Assert.Equal("changed elsewhere", (await Templates.GetAsync(copy.Id)).Description);
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<TemplatePage> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(text, StringComparison.Ordinal));
}
