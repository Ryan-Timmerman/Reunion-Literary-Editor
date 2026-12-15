using Bunit;
using Microsoft.AspNetCore.Components;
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
}
