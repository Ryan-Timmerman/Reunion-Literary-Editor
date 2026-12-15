using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The manuscript and statistics part of the settings page (F-17.2, F-80.2, A.9).</summary>
public sealed class UniverseSettingsPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;

    public UniverseSettingsPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync()
    {
        await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();
        _universe = await Get<UniverseService>().CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    private IRenderedComponent<UniverseSettings> Open()
    {
        var page = Render<UniverseSettings>(p => p.Add(c => c.UniverseId, _universe.Id));
        page.WaitForElement("input[name=authorName]");
        return page;
    }

    [Fact]
    public void The_rates_show_their_defaults_until_they_are_set_A9()
    {
        var page = Open();

        Assert.Equal("", page.Find("input[name=authorName]").GetAttribute("value") ?? "");
        Assert.Equal("350", page.Find("[name=wordsPerPage]").GetAttribute("value"));
        Assert.Equal("357", page.Find("[name=wordsPerMinute]").GetAttribute("value"));
        Assert.Equal("100000", page.Find("[name=typicalBookLength]").GetAttribute("value"));
    }

    [Fact]
    public async Task The_author_name_is_saved_as_a_universe_setting_and_shows_on_the_next_manuscript_F17_2()
    {
        var page = Open();

        await page.Find("input[name=authorName]").ChangeAsync(new ChangeEventArgs { Value = "  Ada Lovelace " });

        page.WaitForAssertion(async () =>
            Assert.Equal("Ada Lovelace", (await Get<SettingsService>().GetSettingsAsync(_universe.Id))["ManuscriptAuthorName"]));
    }

    [Fact]
    public async Task Clearing_a_rate_keeps_a_description_that_is_not_applied_yet()
    {
        var page = Open();
        await page.Find("[name=universeDescription]").InputAsync(new ChangeEventArgs { Value = "Typed" });

        await page.Find("[name=wordsPerPage]").ChangeAsync(new ChangeEventArgs { Value = "" });

        Assert.Contains("Typed", page.Find("[name=universeDescription]").OuterHtml);
    }

    [Theory]
    [InlineData("wordsPerPage", "350")]
    [InlineData("wordsPerMinute", "357")]
    [InlineData("typicalBookLength", "100000")]
    public async Task Clearing_a_rate_shows_the_saved_value_again(string name, string saved)
    {
        var page = Open();

        await page.Find($"[name={name}]").ChangeAsync(new ChangeEventArgs { Value = "" });

        page.WaitForAssertion(() => Assert.Equal(saved, page.Find($"[name={name}]").GetAttribute("value")));
    }

    [Fact]
    public async Task Saved_rates_are_what_the_page_and_statistics_use_A9()
    {
        await Get<SettingsService>().SetSettingAsync(_universe.Id, "WordsPerPage", "250");
        await Get<SettingsService>().SetSettingAsync(_universe.Id, "ManuscriptAuthorName", "Grace");

        var page = Open();

        Assert.Equal("250", page.Find("[name=wordsPerPage]").GetAttribute("value"));
        Assert.Equal("Grace", page.Find("input[name=authorName]").GetAttribute("value"));
        Assert.Equal(250, (await Get<StatisticsService>().GetAssumptionsAsync(_universe.Id)).WordsPerPage);
    }
}
