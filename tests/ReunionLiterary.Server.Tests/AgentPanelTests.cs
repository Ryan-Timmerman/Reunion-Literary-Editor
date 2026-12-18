using Bunit;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;
using ReunionLiterary.Server.Accounts;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;

namespace ReunionLiterary.Server.Tests;

/// <summary>A universe's agent panel (W-14.1, W-14.3), on PostgreSQL: agent access exists only on a server with accounts.</summary>
public sealed class AgentPanelTests(PostgresServer server) : BunitContext, IAsyncLifetime
{
    private readonly ActingUser _user = new();
    private TestDatabase? _database;
    private Guid _universeId;

    public async ValueTask InitializeAsync()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _database = await server.AsAppRole.CreateDatabaseAsync();
        Services.AddDataProtection();
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton(_user);
        _database.AddTo(Services);
        Services.AddReunionServerAccess();
        Services.AddReunionAccounts(_database.AdminConnectionString!);
        Services.AddReunionUi(sp => sp.GetRequiredService<ActingUser>());

        await Services.GetRequiredService<DatabaseInitializer>().InitializeAsync();
        await Services.MigrateAccountsAsync();
        var setup = await Services.GetRequiredService<AccountService>().SetupAsync(Services.GetRequiredService<SetupToken>().Create(), "owner", "correct horse battery", "Owner");
        Assert.True(setup.Succeeded, string.Join(" ", setup.Errors));
        var owner = (await Services.GetRequiredService<UserManager<ReunionIdentityUser>>().FindByNameAsync("owner"))!;
        _user.Become(owner.Id, isAdmin: true);
        await Services.GetRequiredService<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        _universeId = (await Services.GetRequiredService<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Saga")).Id;
    }

    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await base.DisposeAsync();
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }
    }

    [Fact]
    public async Task The_owner_is_warned_and_must_agree_before_asking_for_agents_W_14_1()
    {
        var panel = Render<AgentPanel>(p => p.Add(x => x.UniverseId, _universeId).Add(x => x.Role, UniverseRole.Owner));
        panel.WaitForAssertion(() => Assert.Contains("Your writing will leave this server", panel.Markup, StringComparison.Ordinal));
        Assert.Contains("anything sensitive", panel.Markup, StringComparison.Ordinal);

        var ask = panel.Find("button:contains('Ask to allow agents')");
        Assert.True(ask.HasAttribute("disabled"));

        panel.Find(".rl-agent-warning input[type=checkbox]").Change(true);
        panel.Find("button:contains('Ask to allow agents')").Click();

        panel.WaitForAssertion(() => Assert.Contains("rl-agent-reminder", panel.Markup, StringComparison.Ordinal));
        Assert.DoesNotContain("Your writing will leave this server", panel.Markup, StringComparison.Ordinal);
        var state = await Services.GetRequiredService<AgentService>().GetStateAsync(_universeId);
        Assert.Equal(AgentAccessState.Requested, state.State);
    }
}
