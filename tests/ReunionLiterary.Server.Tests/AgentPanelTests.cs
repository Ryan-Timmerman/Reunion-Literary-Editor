using Bunit;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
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
/// A universe's agent panel (W-14.1, W-14.3, W-14.7) and where agents' changes are attributed (W-14.6), on PostgreSQL: agent access exists
/// only on a server with accounts. The clock starts just before New York's clocks go back (2026-11-01, 06:00 UTC), so the repeated hour can be
/// tested.
/// </summary>
public sealed class AgentPanelTests(PostgresServer server) : BunitContext, IAsyncLifetime
{
    private readonly ActingUser _user = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero));
    private TestDatabase? _database;
    private Guid _universeId;
    private Guid _ownerId;

    public async ValueTask InitializeAsync()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _database = await server.AsAppRole.CreateDatabaseAsync();
        Services.AddDataProtection();
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton(_user);
        Services.AddSingleton(new InstanceInfo(ReleaseChannel.Beta)); // a build that opens a protected universe read-only (F-05.5)
        _database.AddTo(Services);
        Data.Sqlite.UniverseFileServiceCollectionExtensions.AddReunionUniverseFiles(Services); // the settings page offers downloads
        Services.AddScoped<IHostAccount, SignedInAccount>(); // the settings page shows agents only on a server with accounts
        Services.AddReunionServerAccess();
        Services.AddReunionAccounts(_database.AdminConnectionString!);
        Services.AddReunionUi(sp => sp.GetRequiredService<ActingUser>());

        await Services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        await Services.MigrateAccountsAsync();
        var setup = await Services.GetRequiredService<AccountService>().SetupAsync(Services.GetRequiredService<SetupToken>().Create(), "owner", "correct horse battery", "Owner");
        Assert.True(setup.Succeeded, string.Join(" ", setup.Errors));
        _ownerId = (await Services.GetRequiredService<UserManager<ReunionIdentityUser>>().FindByNameAsync("owner"))!.Id;
        _user.Become(_ownerId, isAdmin: true);
        await Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        _universeId = (await Get<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Saga")).Id;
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

    private void Tick(int minutes = 1) => _clock.Advance(TimeSpan.FromMinutes(minutes));

    private IRenderedComponent<AgentPanel> Panel(UniverseRole role = UniverseRole.Owner, bool canWrite = true)
    {
        var panel = Render<AgentPanel>(p => p.Add(x => x.UniverseId, _universeId).Add(x => x.Role, role).Add(x => x.CanWrite, canWrite));
        // Preview is off until the start time is set, the last step of loading: before that the panel is only partly ready.
        panel.WaitForAssertion(() => Assert.False(panel.Find("button:contains('Preview')").HasAttribute("disabled")));
        return panel;
    }

    /// <summary>Asks for agents, approves them (the owner is an administrator here) and makes a token; returns its ID.</summary>
    private async Task<Guid> ApprovedTokenAsync()
    {
        await Get<AgentService>().RequestAsync(_universeId);
        Tick();
        await Get<AgentService>().ApproveAsync(_universeId);
        Tick();
        return (await Get<AgentService>().CreateTokenAsync("Drafting bot", UniverseRole.Editor, TimeSpan.FromDays(30))).Info.Id;
    }

    /// <summary>Runs <paramref name="work"/> as an agent acting for the owner (never as an administrator, W-14.10).</summary>
    private async Task<T> AsAgentAsync<T>(Guid token, Func<Task<T>> work)
    {
        _user.Become(_ownerId, isAdmin: false);
        _user.AgentTokenId = token;
        try
        {
            return await work();
        }
        finally
        {
            _user.AgentTokenId = null;
            _user.Become(_ownerId, isAdmin: true);
        }
    }

    private async Task<Dictionary<string, Guid>> TypesAsync() =>
        (await Get<UniverseService>().GetStructureRowsAsync(_universeId)).NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);

    private async Task<Guid> RootAsync() => (await Get<UniverseService>().GetAsync(_universeId)).RootNodeId;

    [Fact]
    public async Task The_owner_is_warned_and_must_agree_before_asking_for_agents_W_14_1()
    {
        var panel = Panel();
        Assert.Contains("Your writing will leave this server", panel.Markup, StringComparison.Ordinal);
        Assert.Contains("anything sensitive", panel.Markup, StringComparison.Ordinal);

        var ask = panel.Find("button:contains('Ask to allow agents')");
        Assert.True(ask.HasAttribute("disabled"));

        panel.Find(".rl-agent-warning input[type=checkbox]").Change(true);
        panel.Find("button:contains('Ask to allow agents')").Click();

        panel.WaitForAssertion(() => Assert.Contains("rl-agent-reminder", panel.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Your writing will leave this server", panel.Markup, StringComparison.Ordinal);
        var state = await Get<AgentService>().GetStateAsync(_universeId);
        Assert.Equal(AgentAccessState.Requested, state.State);
    }

    [Fact]
    public void The_disabled_request_button_says_why_to_screen_readers_W_14_1()
    {
        var panel = Panel();
        var ask = panel.Find("button:contains('Ask to allow agents')");
        var describedBy = ask.GetAttribute("aria-describedby");
        Assert.False(string.IsNullOrEmpty(describedBy));
        var reason = panel.Find($"#{describedBy}");
        Assert.Contains("I understand", reason.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void Withdrawing_the_request_asks_for_agreement_again_W_14_1()
    {
        var panel = Panel();
        panel.Find(".rl-agent-warning input[type=checkbox]").Change(true);
        panel.Find("button:contains('Ask to allow agents')").Click();
        panel.WaitForAssertion(() => Assert.Contains("Withdraw the request", panel.Markup, StringComparison.Ordinal));

        panel.Find("button:contains('Withdraw the request')").Click();

        panel.WaitForAssertion(() => Assert.Contains("Your writing will leave this server", panel.Markup, StringComparison.Ordinal));
        Assert.False(panel.Find(".rl-agent-warning input[type=checkbox]").HasAttribute("checked"));
        Assert.True(panel.Find("button:contains('Ask to allow agents')").HasAttribute("disabled"));
    }

    [Fact]
    public async Task A_time_the_clocks_skipped_is_read_as_the_moment_after_and_does_not_break_the_page_W_14_7()
    {
        Get<SessionState>().SetSavedTimeZone("America/New_York");
        var panel = Panel();
        var picker = panel.FindComponent<Radzen.Blazor.RadzenDatePicker<DateTime?>>();
        await panel.InvokeAsync(() => picker.Instance.ValueChanged.InvokeAsync(new DateTime(2027, 3, 14, 2, 30, 0))); // 02:00 became 03:00

        var ex = await Record.ExceptionAsync(() => panel.Find("button:contains('Preview')").ClickAsync(new()));

        Assert.Null(ex);
        panel.WaitForAssertion(() => Assert.Contains("Would put back", panel.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_default_time_is_exactly_when_agents_were_allowed_even_in_the_repeated_hour_W_14_7()
    {
        Get<SessionState>().SetSavedTimeZone("America/New_York");
        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 1, 5, 10, 0, TimeSpan.Zero)); // 01:10 EDT, the first of two 01:10s
        var token = await ApprovedTokenAsync(); // allowed at 05:11 UTC
        Tick(20);
        var types = await TypesAsync();
        var root = await RootAsync();
        await AsAgentAsync(token, () => Get<NodeService>().CreateAsync(root, types["topic"], "Agent topic")); // 05:31 UTC, 01:31 EDT
        _clock.SetUtcNow(new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));

        var panel = Panel();
        panel.Find("button:contains('Preview')").Click();

        // Read back from local time, 01:11 would mean the later 01:11 (06:11 UTC) and miss the agent's item.
        panel.WaitForAssertion(() => Assert.Contains("remove 1 item an agent made", panel.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void Undo_and_delete_for_good_need_a_time_W_14_7()
    {
        var panel = Panel();
        var picker = panel.FindComponent<Radzen.Blazor.RadzenDatePicker<DateTime?>>();
        panel.InvokeAsync(() => picker.Instance.ValueChanged.InvokeAsync(null));

        panel.WaitForAssertion(() => Assert.True(panel.Find("button:contains('Preview')").HasAttribute("disabled")));
        Assert.True(panel.Find("button:contains('Undo')").HasAttribute("disabled"));
        Assert.True(panel.Find("button:contains('Delete for good')").HasAttribute("disabled"));
    }

    [Fact]
    public void Delete_for_good_is_off_while_documents_only_is_ticked_since_it_removes_everything_W_14_7()
    {
        var panel = Panel();
        Assert.False(panel.Find("button:contains('Delete for good')").HasAttribute("disabled"));

        panel.Find("input.rl-agent-documents-only").Change(true);

        panel.WaitForAssertion(() => Assert.True(panel.Find("button:contains('Delete for good')").HasAttribute("disabled")));
        Assert.Contains("items and documents", panel.Markup, StringComparison.Ordinal);
        Assert.False(panel.Find("button:contains('Undo')").HasAttribute("disabled"));
    }

    [Fact]
    public void A_read_only_universe_offers_no_undo_or_delete_and_says_why_W_14_7()
    {
        var panel = Panel(canWrite: false);

        Assert.Empty(panel.FindAll("button:contains('Undo')"));
        Assert.Empty(panel.FindAll("button:contains('Delete for good')"));
        Assert.Contains("read-only", panel.Markup, StringComparison.Ordinal);
        Assert.False(panel.Find("button:contains('Preview')").HasAttribute("disabled")); // looking changes nothing
    }

    [Fact]
    public async Task A_protected_universe_opened_read_only_shows_the_agent_panel_read_only_F_05_5_W_14_7()
    {
        await Get<SettingsService>().SetSettingAsync(_universeId, UniverseSettingKeys.IsProtected, "true");

        var page = Render<UniverseSettings>(p => p.Add(x => x.UniverseId, _universeId));
        page.WaitForAssertion(() => Assert.Contains("Undo agents", page.Markup, StringComparison.Ordinal));

        Assert.Empty(page.FindAll("button:contains('Delete for good')"));
        Assert.DoesNotContain(page.FindAll("button"), b => b.TextContent.Trim() == "Undo");
    }

    [Fact]
    public async Task The_version_list_names_the_agent_that_saved_a_revision_W_14_6()
    {
        var token = await ApprovedTokenAsync();
        var types = await TypesAsync();
        var root = await RootAsync();
        var topic = await Get<NodeService>().CreateAsync(root, types["topic"], "Topic");
        var notes = await Get<NodeService>().CreateAsync(topic.NodeId, types["planningDocument"], "Notes");
        Tick();
        await AsAgentAsync(token, async () =>
        {
            var empty = (await Get<DocumentService>().GetAsync(notes.NodeId))!;
            return await Get<DocumentService>().SaveAsync(empty.RevisionId, "<p>From the agent</p>");
        });

        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .NavigateTo($"universe/{_universeId:D}/library?node={notes.NodeId:D}");
        var page = Render<LibraryPage>(p => p.Add(x => x.UniverseId, _universeId));

        page.WaitForAssertion(() => Assert.Contains("via agent: Drafting bot", page.Find(".rl-library-revisions").TextContent, StringComparison.Ordinal));
        Assert.Single(page.FindAll(".rl-library-revisions .rl-agent-badge")); // the person's empty first revision has none
    }

    [Fact]
    public async Task The_delete_log_names_the_agent_that_deleted_and_restored_an_item_W_14_6()
    {
        var token = await ApprovedTokenAsync();
        var types = await TypesAsync();
        var root = await RootAsync();
        var person = await Get<NodeService>().CreateAsync(root, types["person"], "Ada");
        var gone = await Get<NodeService>().CreateAsync(root, types["person"], "Bea");
        Tick();
        await AsAgentAsync(token, async () =>
        {
            await Get<NodeService>().DeleteAsync(person.RevisionId);
            return 0;
        });
        Tick();
        await Get<NodeService>().DeleteAsync(gone.RevisionId); // a person's delete: no badge
        Tick();
        await AsAgentAsync(token, () => Get<NodeService>().UndeleteAsync(person.NodeId));

        var page = Render<DeleteLogPage>(p => p.Add(x => x.UniverseId, _universeId));
        page.WaitForElement(".rl-deletelog");
        page.Find("input[type=checkbox]").Change(true); // show restored entries too

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".rl-deleted-row").Count));
        var ada = page.FindAll(".rl-deleted-row").Single(r => r.TextContent.Contains("Ada", StringComparison.Ordinal));
        Assert.Equal(2, ada.QuerySelectorAll(".rl-agent-badge").Length); // deleted and restored by the agent
        Assert.Contains("via agent: Drafting bot", ada.TextContent, StringComparison.Ordinal);
        var bea = page.FindAll(".rl-deleted-row").Single(r => r.TextContent.Contains("Bea", StringComparison.Ordinal));
        Assert.Empty(bea.QuerySelectorAll(".rl-agent-badge"));
    }
}

/// <summary>A signed-in account on a server with accounts, as the web host's own <c>IHostAccount</c> reports it.</summary>
internal sealed class SignedInAccount : IHostAccount
{
    public bool HasAccounts => true;

    public string DisplayName => "Owner";

    public string SignOutPath => "account/signout";
}
