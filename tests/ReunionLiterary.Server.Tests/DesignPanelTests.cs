using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Radzen.Blazor;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Build;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;
using ReunionLiterary.Server.Accounts;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;

namespace ReunionLiterary.Server.Tests;

/// <summary>
/// Designs in the app (W-14.12): the <c>?design=</c> link, the New universe panel and the dashboard. On PostgreSQL, because
/// designs exist only on a server with accounts.
/// </summary>
public sealed class DesignPanelTests(PostgresServer server) : BunitContext, IAsyncLifetime
{
    private const string NotFound = "That design wasn't found.";

    private readonly ActingUser _user = new();
    private readonly SwitchableAccount _account = new();
    private readonly RecordingSaver _saver = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
    private TestDatabase? _database;
    private Guid _ownerId;

    public async ValueTask InitializeAsync()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _database = await server.AsAppRole.CreateDatabaseAsync();
        Services.AddDataProtection();
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton(_user);
        Services.AddSingleton(new InstanceInfo(ReleaseChannel.Beta));
        _database.AddTo(Services);
        Data.Sqlite.UniverseFileServiceCollectionExtensions.AddReunionUniverseFiles(Services);
        Services.AddSingleton<IHostAccount>(_account);
        Services.AddSingleton<IFileSaver>(_saver);
        Services.AddReunionServerAccess();
        Services.AddReunionAccounts(_database.AdminConnectionString!);
        Services.AddReunionUi(sp => sp.GetRequiredService<ActingUser>());

        await Services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        await Services.MigrateAccountsAsync();
        var setup = await Get<AccountService>().SetupAsync(Get<SetupToken>().Create(), "owner", "correct horse battery", "Owner");
        Assert.True(setup.Succeeded, string.Join(" ", setup.Errors));
        _ownerId = (await Get<UserManager<ReunionIdentityUser>>().FindByNameAsync("owner"))!.Id;
        _user.Become(_ownerId, isAdmin: true);
        await Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        await Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowEveryoneSharing, true);
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    private NavigationManager Navigation => Get<NavigationManager>();

    private static StructureBlueprint Blueprint(string name = "Harbor Street", string description = "A detective series", string type = "Case") => new()
    {
        Name = name,
        Description = description,
        Views = [new() { Key = "books", Name = "Books" }],
        ItemTypes = [new() { Key = "case", Name = type, Plural = type + "s", View = "books" }],
    };

    private async Task<StructureDesignInfo> SaveAsync(StructureBlueprint? blueprint = null, Guid? id = null, int? version = null)
    {
        _clock.Advance(TimeSpan.FromSeconds(1));
        return (await Get<StructureDesignService>().SaveAsync(blueprint ?? Blueprint(), id, version)).Design!.Info;
    }

    /// <summary>The dashboard, opened on <c>?design=</c>, once its panel has something to say about the link.</summary>
    private IRenderedComponent<Dashboard> Open(string link)
    {
        Navigation.NavigateTo($"?design={link}");
        var page = Render<Dashboard>();
        page.WaitForElement("input[placeholder='My Saga']");
        return page;
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<IComponent> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim().EndsWith(text, StringComparison.Ordinal));

    private static string Value(IRenderedComponent<IComponent> page, string selector)
    {
        var element = page.Find(selector);
        return element.GetAttribute("value") ?? element.TextContent;
    }

    private static string Name(IRenderedComponent<IComponent> page) => Value(page, "input[name=newName]");

    private static string Description(IRenderedComponent<IComponent> page) => Value(page, "textarea[name=newDescription]");

    private static Task ChooseAsync(IRenderedComponent<IComponent> page, string source) =>
        page.InvokeAsync(async () =>
        {
            var dropDown = page.FindComponent<RadzenDropDown<string>>().Instance;
            await dropDown.ValueChanged.InvokeAsync(source);
            await dropDown.Change.InvokeAsync(source);
        });

    private async Task<UniverseSummary> CreatedAsync(string name)
    {
        var universes = Get<UniverseService>();
        return (await universes.ListAsync()).Single(u => u.Name == name);
    }

    [Fact]
    public async Task A_design_link_opens_the_panel_filled_in_and_Create_makes_that_universe_W_14_12()
    {
        await Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        var token = (await Get<AgentService>().CreateTokenAsync("Laptop assistant", UniverseRole.Editor, TimeSpan.FromDays(30))).Info.Id;
        _user.AgentTokenId = token;
        _user.Become(_ownerId, isAdmin: false);
        var design = await SaveAsync();
        _user.AgentTokenId = null;
        _user.Become(_ownerId, isAdmin: true);

        var page = Open($"{design.Id:D}");

        page.WaitForAssertion(() => Assert.Contains("Designed with <i>Laptop assistant</i>", page.Markup, StringComparison.Ordinal));
        Assert.Equal(("Harbor Street", "A detective series"), (Name(page), Description(page)));
        Assert.Contains("Case", page.Find("[aria-label='Design outline']").TextContent, StringComparison.Ordinal);

        Button(page, "Create").Click();

        page.WaitForAssertion(() => Assert.Contains("/universe/", Navigation.Uri, StringComparison.Ordinal));
        var universe = await CreatedAsync("Harbor Street");
        Assert.EndsWith($"universe/{universe.Id:D}", Navigation.Uri, StringComparison.Ordinal);
        Assert.Contains((await Get<UniverseService>().GetStructureAsync(universe.Id)).NodeTypes, t => t.Key == "case");
        Assert.Equal(universe.Id, (await Get<StructureDesignService>().GetAsync(design.Id)).Info.UniverseId);
    }

    [Fact]
    public async Task Advanced_settings_edit_the_design_and_the_universe_is_still_shared_W_14_12()
    {
        var design = await SaveAsync();
        var page = Open($"{design.Id:D}");
        page.WaitForElement("[aria-label='Design outline']");

        page.Find("input[aria-label='Advanced settings']").Change(true);
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[aria-label='Design outline']")));
        page.FindAll("[role=tab]").Single(t => t.TextContent == "Views").Click();
        page.Find("input[aria-label='New view name']").Input("Timeline");
        page.FindAll("button").Single(b => b.TextContent.Contains("Add view", StringComparison.Ordinal)).Click();
        page.Find("select[aria-label='Who can see it']").Change("everyone");
        Button(page, "Create").Click();

        page.WaitForAssertion(() => Assert.Contains("/universe/", Navigation.Uri, StringComparison.Ordinal));
        var universe = await CreatedAsync("Harbor Street");
        Assert.Contains((await Get<UniverseService>().GetStructureAsync(universe.Id)).Views, v => v.Name == "Timeline");
        Assert.Contains((await Get<SharingService>().GetSharingAsync(universe.Id)).Grants, g => g.AudienceType == GrantAudienceType.Everyone);
        Assert.DoesNotContain((await Get<StructureDesignService>().GetAsync(design.Id)).Structure.Views, v => v.Name == "Timeline");
    }

    [Fact]
    public async Task A_design_revised_meanwhile_is_not_created_until_it_has_been_reloaded_W_14_12()
    {
        var design = await SaveAsync();
        var page = Open($"{design.Id:D}");
        page.WaitForElement("[aria-label='Design outline']");
        await SaveAsync(Blueprint("Dockside", type: "Heist"), design.Id, design.Version);

        Button(page, "Create").Click();

        page.WaitForAssertion(() => Assert.Contains("This design was changed since it was loaded.", page.Markup, StringComparison.Ordinal));
        Assert.Empty(await Get<UniverseService>().ListAsync());
        Assert.True(Button(page, "Create").HasAttribute("disabled"));
        Assert.DoesNotContain("Heist", page.Find("[aria-label='Design outline']").TextContent, StringComparison.Ordinal);

        Button(page, "Reload the design").Click();

        page.WaitForAssertion(() => Assert.Contains("Heist", page.Find("[aria-label='Design outline']").TextContent, StringComparison.Ordinal));
        Assert.Equal("Dockside", Name(page)); // never typed, so it follows the design
        Button(page, "Create").Click();
        page.WaitForAssertion(() => Assert.Contains("/universe/", Navigation.Uri, StringComparison.Ordinal));
        Assert.Contains((await Get<UniverseService>().GetStructureAsync((await CreatedAsync("Dockside")).Id)).NodeTypes, t => t.Name == "Heist");
    }

    [Fact]
    public async Task Choosing_a_design_fills_only_what_the_user_has_not_typed_W_14_12()
    {
        var first = await SaveAsync();
        var second = await SaveAsync(Blueprint("Dockside", "Smugglers"));
        var page = Render<NewUniversePanel>();
        page.WaitForElement("input[type=file]"); // loaded: loading chooses a source of its own
        page.Find("input[placeholder='My Saga']").Change("My own name");

        await ChooseAsync(page, $"d:{first.Id:D}");

        page.WaitForAssertion(() => Assert.Equal(("My own name", "A detective series"), (Name(page), Description(page))));
        await ChooseAsync(page, $"d:{second.Id:D}");
        page.WaitForAssertion(() => Assert.Equal(("My own name", "Smugglers"), (Name(page), Description(page))));
        await ChooseAsync(page, $"t:{BuiltInTemplates.TrwEdit3ClassicId:D}");
        Assert.Equal(("My own name", "Smugglers"), (Name(page), Description(page)));
        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[aria-label='Design outline']")));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("0197a000-0000-7000-8000-000000000000")]
    [InlineData("someone else's")]
    public async Task A_link_to_no_design_of_yours_says_so_and_the_panel_still_works_W_14_12(string link)
    {
        if (link == "someone else's")
        {
            var other = Guid.CreateVersion7();
            await Get<UserService>().EnsureAsync(other, "Other");
            _user.Become(other, isAdmin: false);
            link = (await SaveAsync()).Id.ToString("D");
            _user.Become(_ownerId, isAdmin: true);
        }

        var page = Open(link);

        page.WaitForAssertion(() => Assert.Contains(NotFound, page.Find("section").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain("Harbor Street", page.Markup, StringComparison.Ordinal);
        page.Find("input[placeholder='My Saga']").Change("Family");
        Button(page, "Create").Click();
        page.WaitForAssertion(() => Assert.Contains("/universe/", Navigation.Uri, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_used_design_links_to_its_universe_and_is_no_longer_offered_W_14_12()
    {
        var design = await SaveAsync();
        var universe = await Get<UniverseService>().CreateFromDesignAsync(design.Id, design.Version, "Made already");

        var page = Open($"{design.Id:D}");

        page.WaitForAssertion(() => Assert.Contains("A universe has already been created from this design.", page.Markup, StringComparison.Ordinal));
        Assert.Contains("Open “Made already”", page.Markup, StringComparison.Ordinal);
        Assert.Contains($"universe/{universe.Id:D}", page.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Design: ", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Deleting_a_design_takes_two_clicks_and_clears_the_link_W_14_12()
    {
        var design = await SaveAsync();
        var page = Open($"{design.Id:D}");
        page.WaitForElement("[aria-label='Design outline']");

        Button(page, "Delete this design").Click();
        Assert.Single(await Get<StructureDesignService>().ListAsync());
        Button(page, "Click again to delete the design").Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll("[aria-label='Design outline']")));
        Assert.Empty(await Get<StructureDesignService>().ListAsync());
        Assert.DoesNotContain("design=", Navigation.Uri, StringComparison.Ordinal);
        Assert.DoesNotContain("Design: Harbor Street", page.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_link_followed_on_an_open_dashboard_opens_the_panel_and_Cancel_clears_it_W_14_12()
    {
        var design = await SaveAsync();
        var page = Render<Dashboard>();
        page.WaitForAssertion(() => Assert.Contains("No universes yet", page.Markup, StringComparison.Ordinal));
        Assert.Empty(page.FindComponents<NewUniversePanel>());

        await page.InvokeAsync(() => Navigation.NavigateTo($"?design={design.Id:D}"));

        page.WaitForElement("[aria-label='Design outline']");
        Button(page, "Cancel").Click();
        page.WaitForAssertion(() => Assert.Empty(page.FindComponents<NewUniversePanel>()));
        Assert.DoesNotContain("design=", Navigation.Uri, StringComparison.Ordinal);

        await page.InvokeAsync(() => Navigation.NavigateTo($"?design={design.Id:D}"));
        page.WaitForElement("[aria-label='Design outline']"); // the same link works again
    }

    [Fact]
    public void A_guest_is_asked_to_sign_in_and_comes_back_to_the_link_W_14_12()
    {
        _account.Guest = true;
        var id = Guid.CreateVersion7();
        Navigation.NavigateTo($"?design={id:D}&next=https%3A%2F%2Fexample.com");

        var page = Render<Dashboard>();

        page.WaitForAssertion(() => Assert.Contains("Sign in to see this design", page.Markup, StringComparison.Ordinal));
        Assert.Equal($"login?ReturnUrl=%2F%3Fdesign%3D{id:D}", page.Find("a:contains('Sign in to see this design')").GetAttribute("href"));
        Assert.Empty(page.FindComponents<NewUniversePanel>());
    }

    [Fact]
    public async Task A_share_code_is_shown_once_can_be_stopped_and_gives_another_account_a_copy_W_14_12()
    {
        var design = await SaveAsync();
        var page = Open($"{design.Id:D}");
        page.WaitForElement("[aria-label='Design outline']");

        Button(page, "Share with a code").Click();

        page.WaitForAssertion(() => Assert.Contains("A share code works until", page.Markup, StringComparison.Ordinal));
        var code = page.Find("input[aria-label='New share code']").GetAttribute("value")!;
        Assert.StartsWith("rld_", code, StringComparison.Ordinal);
        Assert.DoesNotContain("rld_", Navigation.Uri, StringComparison.Ordinal);
        Button(page, "Done").Click();
        page.WaitForAssertion(() => Assert.DoesNotContain("rld_", page.Markup, StringComparison.Ordinal));

        var other = Guid.CreateVersion7();
        await Get<UserService>().EnsureAsync(other, "Other");
        _user.Become(other, isAdmin: false);
        var theirs = Render<NewUniversePanel>();
        theirs.WaitForElement("input[name=shareCode]").Change(code);
        Button(theirs, "Add the design").Click();

        theirs.WaitForAssertion(() => Assert.Contains("Harbor Street", theirs.Find("section").TextContent, StringComparison.Ordinal));
        theirs.WaitForElement("[aria-label='Design outline']");
        Assert.Equal(("Harbor Street", "A detective series"), (Name(theirs), Description(theirs)));
        Assert.Null(Assert.Single(await Get<StructureDesignService>().ListAsync()).AgentName);

        _user.Become(_ownerId, isAdmin: true);
        Button(page, "Stop sharing").Click();
        page.WaitForAssertion(() => Assert.DoesNotContain("A share code works until", page.Markup, StringComparison.Ordinal));

        _user.Become(other, isAdmin: false);
        theirs.Find("input[name=shareCode]").Change(code);
        Button(theirs, "Add the design").Click();
        theirs.WaitForAssertion(() => Assert.Contains("That code doesn't work.", theirs.Find("section").TextContent, StringComparison.Ordinal));
        _user.Become(_ownerId, isAdmin: true);
    }

    [Fact]
    public async Task A_design_saved_as_a_file_can_be_opened_again_and_created_from_W_14_12()
    {
        var design = await SaveAsync(Blueprint("Harbor: Street?"));
        var page = Open($"{design.Id:D}");
        page.WaitForElement("[aria-label='Design outline']");

        Button(page, "Save as file").Click();

        page.WaitForAssertion(() => Assert.Contains("Saved it.", page.Markup, StringComparison.Ordinal));
        Assert.Equal("Harbor Street.reunion-structure.json", _saver.Name);
        var read = StructureDesignFile.Read(_saver.Data!);
        Assert.Equal("Harbor: Street?", read.Design!.Name);

        await Get<StructureDesignService>().DeleteAsync(design.Id);
        var other = Render<NewUniversePanel>();
        other.WaitForElement("input[type=file]");
        other.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(_saver.Data!, _saver.Name));
        other.WaitForElement("[aria-label='Design outline']");
        Assert.Empty(await Get<StructureDesignService>().ListAsync()); // the file is not saved on the server
        Button(other, "Create").Click();
        other.WaitForAssertion(() => Assert.Contains("/universe/", Navigation.Uri, StringComparison.Ordinal));
        Assert.Contains((await Get<UniverseService>().GetStructureAsync((await CreatedAsync("Harbor: Street?")).Id)).NodeTypes, t => t.Key == "case");
    }

    [Fact]
    public void The_Agents_page_says_an_agent_can_design_a_universe_and_where_the_interview_goes_W_14_12()
    {
        var page = Render<AgentTokensPage>();

        Assert.Contains("help you design a new universe", page.Markup, StringComparison.Ordinal);
        Assert.Contains("What you tell it in that interview goes to the AI model", page.Markup, StringComparison.Ordinal);
    }

    // Holds a design's row, so whatever writes it waits until the returned transaction ends.
    private async Task<IAsyncDisposable> HoldAsync(string sql)
    {
        var connection = new NpgsqlConnection(_database!.AdminConnectionString!);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            await command.ExecuteNonQueryAsync();
        }

        return new Held(connection, transaction);
    }

    private Task<IAsyncDisposable> HoldRowAsync(Guid designId) =>
        HoldAsync($"SELECT 1 FROM \"StructureDesigns\" WHERE \"Id\" = '{designId:D}' FOR UPDATE");

    private async Task<IRenderedComponent<NewUniversePanel>> ChosenAsync(Guid designId)
    {
        var page = Render<NewUniversePanel>();
        page.WaitForElement("input[type=file]");
        await ChooseAsync(page, $"d:{designId:D}");
        page.WaitForElement("[aria-label='Design outline']");
        return page;
    }

    private static bool Disabled(IRenderedComponent<IComponent> page, string text) => Button(page, text).HasAttribute("disabled");

    [Fact]
    public async Task A_share_code_that_arrives_after_another_design_was_chosen_is_withdrawn_W_14_12()
    {
        var alpha = await SaveAsync(Blueprint("Alpha"));
        var beta = await SaveAsync(Blueprint("Beta"));
        var page = await ChosenAsync(alpha.Id);

        await using (await HoldRowAsync(alpha.Id))
        {
            Button(page, "Share with a code").Click();
            await ChooseAsync(page, $"d:{beta.Id:D}"); // the dropdown is disabled, but a choice already on its way still arrives
            page.WaitForAssertion(() => Assert.Equal("Beta", Name(page)));
        }

        page.WaitForAssertion(() => Assert.False(Disabled(page, "Share with a code")));
        Assert.Empty(page.FindAll("input[aria-label='New share code']"));
        Assert.DoesNotContain("A share code works until", page.Markup, StringComparison.Ordinal);
        Assert.Null(await Get<StructureDesignService>().GetShareExpiryAsync(alpha.Id));
    }

    [Fact]
    public async Task Nothing_else_can_be_started_while_a_share_code_is_made_or_stopped_W_14_12()
    {
        var design = await SaveAsync();
        var page = await ChosenAsync(design.Id);
        bool Busy() => Disabled(page, "Delete this design") && Disabled(page, "Create")
            && page.FindComponent<RadzenDropDown<string>>().Instance.Disabled;

        await using (await HoldRowAsync(design.Id))
        {
            Button(page, "Share with a code").Click();
            page.WaitForAssertion(() => Assert.True(Disabled(page, "Share with a code") && Busy()));
        }

        page.WaitForElement("input[aria-label='New share code']");
        await using (await HoldRowAsync(design.Id))
        {
            Button(page, "Stop sharing").Click();
            page.WaitForAssertion(() => Assert.True(Disabled(page, "Stop sharing") && Disabled(page, "New share code") && Busy()));
        }

        page.WaitForAssertion(() => Assert.DoesNotContain("A share code works until", page.Markup, StringComparison.Ordinal));
        Assert.False(Disabled(page, "Create"));
    }

    [Fact]
    public async Task A_link_still_loading_does_not_override_the_source_the_user_chose_W_14_12()
    {
        var design = await SaveAsync();
        var page = Render<NewUniversePanel>();
        page.WaitForElement("input[type=file]");
        var history = $"t:{BuiltInTemplates.HistoryId:D}";

        await using (await HoldAsync("LOCK TABLE \"StructureDesigns\" IN ACCESS EXCLUSIVE MODE"))
        {
            page.Render(p => p.Add(x => x.DesignLink, design.Id.ToString("D")));
            await ChooseAsync(page, history);
        }

        await Task.Delay(1000);
        Assert.Equal(history, page.FindComponent<RadzenDropDown<string>>().Instance.Value);
        Assert.Empty(page.FindAll("[aria-label='Design outline']"));
        Assert.Equal("", Name(page));
    }

    [Fact]
    public async Task A_used_design_can_be_deleted_from_its_link_W_14_12()
    {
        var design = await SaveAsync();
        await Get<UniverseService>().CreateFromDesignAsync(design.Id, design.Version, "Made already");
        var page = Open($"{design.Id:D}");
        page.WaitForAssertion(() => Assert.Contains("A universe has already been created from this design.", page.Markup, StringComparison.Ordinal));

        Button(page, "Delete this design").Click();
        Assert.Single(await Get<StructureDesignService>().ListAsync());
        Button(page, "Click again to delete the design").Click();

        page.WaitForAssertion(() => Assert.DoesNotContain("A universe has already been created", page.Markup, StringComparison.Ordinal));
        Assert.Empty(await Get<StructureDesignService>().ListAsync());
        Assert.DoesNotContain("design=", Navigation.Uri, StringComparison.Ordinal);
        await CreatedAsync("Made already"); // the universe stays
    }

    [Fact]
    public async Task Create_waits_while_a_file_is_being_read_W_14_12()
    {
        var page = Render<NewUniversePanel>();
        page.WaitForElement("input[type=file]");
        page.Find("input[placeholder='My Saga']").Change("Family");
        var file = new SlowFile(StructureDesignFile.Write(Blueprint()));
        var input = page.FindComponent<InputFile>().Instance;

        var reading = page.InvokeAsync(() => input.OnChange.InvokeAsync(new InputFileChangeEventArgs([file])));

        page.WaitForAssertion(() => Assert.True(Disabled(page, "Create")));
        Assert.True(page.FindComponent<RadzenDropDown<string>>().Instance.Disabled);
        file.Ready.SetResult();
        await reading;
        page.WaitForAssertion(() => Assert.False(Disabled(page, "Create")));
        page.WaitForElement("[aria-label='Design outline']");
    }

    private sealed class Held(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await transaction.CommitAsync();
            await transaction.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    // A file whose content doesn't arrive until the test says so, as over a slow connection.
    private sealed class SlowFile(byte[] data) : IBrowserFile
    {
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Name => "slow.reunion-structure.json";

        public DateTimeOffset LastModified => default;

        public long Size => data.Length;

        public string ContentType => "application/json";

        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new SlowStream(data, Ready.Task);
    }

    private sealed class SlowStream(byte[] data, Task ready) : MemoryStream(data)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await ready;
            return Read(buffer.Span);
        }
    }

    private sealed class RecordingSaver : IFileSaver
    {
        public string? Name { get; private set; }

        public byte[]? Data { get; private set; }

        public Task<string> SaveAsync(string fileName, string contentType, byte[] data, CancellationToken ct = default)
        {
            (Name, Data) = (fileName, data);
            return Task.FromResult("Saved it.");
        }
    }

    private sealed class SwitchableAccount : IHostAccount
    {
        public bool Guest { get; set; }

        public bool HasAccounts => true;

        public string DisplayName => "Owner";

        public string SignOutPath => "account/signout";

        public bool IsGuest => Guest;
    }
}
