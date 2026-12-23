using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>Advanced settings when creating a universe (F-110.3): the structure is edited for the new universe only.</summary>
public sealed class NewUniversePanelTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();

    public NewUniversePanelTests()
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

    [Fact]
    public async Task A_name_with_an_invisible_character_shows_a_message_and_can_be_corrected_A4()
    {
        var page = Render<NewUniversePanel>();
        void Create() => page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Create", StringComparison.Ordinal)).Click();
        page.Find("input[placeholder='My Saga']").Change("Fam\0ily");

        Create();

        page.WaitForAssertion(() => Assert.Contains("can't be saved", page.Find(".rl-error").TextContent, StringComparison.Ordinal));
        Assert.Empty(await Services.GetRequiredService<UniverseService>().ListAsync());

        page.Find("input[placeholder='My Saga']").Change("Family");
        Create();
        Assert.Single(await Services.GetRequiredService<UniverseService>().ListAsync());
    }

    [Fact]
    public async Task Advanced_settings_change_the_new_universe_but_never_the_template_F110_3()
    {
        var page = Render<NewUniversePanel>();
        page.Find("input[placeholder='My Saga']").Change("Family");
        page.Find("input[aria-label='Advanced settings']").Change(true);
        page.FindAll("[role=tab]").Single(t => t.TextContent == "Views").Click();
        page.Find("input[aria-label='New view name']").Input("Family Timeline");
        page.FindAll("button").Single(b => b.TextContent.Contains("Add view", StringComparison.Ordinal)).Click();

        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Create", StringComparison.Ordinal)).Click();

        var universe = (await Services.GetRequiredService<UniverseService>().ListAsync()).Single(u => u.Name == "Family");
        var structure = await Services.GetRequiredService<UniverseService>().GetStructureAsync(universe.Id);
        Assert.Contains(structure.Views, v => v.Name == "Family Timeline");
        var template = await Services.GetRequiredService<TemplateService>().GetStructureAsync(BuiltInTemplates.TrwEdit3ClassicId);
        Assert.DoesNotContain(template.Views, v => v.Name == "Family Timeline");
        Assert.EndsWith($"universe/{universe.Id:D}", Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_is_blocked_while_the_edited_structure_has_problems_F110_3()
    {
        var page = Render<NewUniversePanel>();
        page.Find("input[placeholder='My Saga']").Change("Family");
        page.Find("input[aria-label='Advanced settings']").Change(true);
        page.FindAll("[role=tab]").Single(t => t.TextContent == "Types").Click();
        page.Find("input[aria-label='New type name']").Input("Orphan");
        page.FindAll("button").Single(b => b.TextContent.Contains("Add type", StringComparison.Ordinal)).Click();

        Assert.True(page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Create", StringComparison.Ordinal)).HasAttribute("disabled"));
    }

    [Fact]
    public void A_local_app_offers_no_designs_and_a_design_link_finds_nothing_W_14_12()
    {
        // The local database has no designs table, so asking it for one would throw.
        var page = Render<NewUniversePanel>(p => p.Add(x => x.DesignLink, Guid.CreateVersion7().ToString("D")));

        page.WaitForAssertion(() => Assert.Contains("wasn't found", page.Find("section").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Design: ", page.Markup, StringComparison.Ordinal);
        Assert.Empty(page.FindAll(".rl-error"));
    }

    private static string DesignFile(string name = "Harbor <script>alert(1)</script>", string type = "Case") => $$"""
        {
          "format": "reunion-structure",
          "version": 1,
          "design": {
            "name": "{{name}}",
            "description": "A detective series",
            "views": [ { "key": "books", "name": "Books" } ],
            "itemTypes": [ { "key": "case", "name": "{{type}}", "plural": "Cases", "view": "books" } ]
          }
        }
        """;

    private static void Upload(IRenderedComponent<NewUniversePanel> page, string text)
    {
        page.WaitForElement("input[type=file]");
        page.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(text, "design.reunion-structure.json"));
    }

    private static AngleSharp.Dom.IElement CreateButton(IRenderedComponent<NewUniversePanel> page) =>
        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith("Create", StringComparison.Ordinal));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_local_app_creates_a_universe_from_a_design_file_W_14_12(bool advanced)
    {
        var page = Render<NewUniversePanel>();
        Assert.DoesNotContain("Share code", page.Markup, StringComparison.OrdinalIgnoreCase);

        Upload(page, DesignFile());

        page.WaitForElement("[aria-label='Design outline']");
        Assert.Empty(page.FindAll("script")); // the file's text is text
        Assert.Contains("Case", page.Find("[aria-label='Design outline']").TextContent, StringComparison.Ordinal);
        if (advanced)
        {
            page.Find("input[aria-label='Advanced settings']").Change(true);
            page.FindAll("[role=tab]").Single(t => t.TextContent == "Views").Click();
            page.Find("input[aria-label='New view name']").Input("Timeline");
            page.FindAll("button").Single(b => b.TextContent.Contains("Add view", StringComparison.Ordinal)).Click();
        }

        CreateButton(page).Click();

        var universes = Services.GetRequiredService<UniverseService>();
        var universe = (await universes.ListAsync()).Single(u => u.Name == "Harbor <script>alert(1)</script>");
        var structure = await universes.GetStructureAsync(universe.Id);
        Assert.Contains(structure.NodeTypes, t => t.Key == "case");
        Assert.Equal(advanced, structure.Views.Any(v => v.Name == "Timeline"));
    }

    [Fact]
    public void A_file_that_is_no_design_or_too_large_says_why_and_changes_nothing_W_14_12()
    {
        var page = Render<NewUniversePanel>();

        Upload(page, "PK not json");
        page.WaitForAssertion(() => Assert.Contains("isn't readable JSON", page.Find("section").TextContent, StringComparison.Ordinal));

        Upload(page, """{ "format": "reunion-structure", "version": 1, "design": { "views": [ { "key": "Bad" } ] } }""");
        page.WaitForAssertion(() => Assert.True(page.FindAll("li").Count(l => l.ParentElement!.ClassName == "rl-error") >= 2));

        Upload(page, new string(' ', StructureDesignFile.MaxBytes + 1));
        page.WaitForAssertion(() => Assert.Contains("larger than the 256 KB", page.Find("section").TextContent, StringComparison.Ordinal));

        Assert.Empty(page.FindAll("[aria-label='Design outline']"));
        Assert.DoesNotContain("File: ", page.Markup, StringComparison.Ordinal);
    }
}
