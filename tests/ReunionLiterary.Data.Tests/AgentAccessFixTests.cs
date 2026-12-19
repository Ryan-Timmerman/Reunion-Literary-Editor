using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Fixes from the Phase 11 review (W-14): deleting a universe agents used, tokens that can only be revoked, token names, ownership
/// transfer and administrator checks. PostgreSQL only (the server has agents), run as the production role (A.11).
/// </summary>
public sealed class AgentAccessFixTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    private Guid _adminId;

    private async Task<UserScope> AdminAsync()
    {
        if (_adminId == Guid.Empty)
        {
            _adminId = await H.NewUserAsync("Admin");
        }

        return H.As(_adminId, isServerAdmin: true);
    }

    /// <summary>The harness user owns a universe; agents are allowed on the server and approved for it.</summary>
    private async Task<ClassicUniverse> ApprovedUniverseAsync()
    {
        await using (var admin = await AdminAsync())
        {
            await admin.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        }

        var u = await H.CreateClassicAsync("Agents welcome");
        await H.Get<AgentService>().RequestAsync(u.Id);
        await using var approver = await AdminAsync();
        await approver.Agents.ApproveAsync(u.Id);
        return u;
    }

    private Task<NewAgentToken> TokenAsync(UniverseRole cap = UniverseRole.Editor) =>
        H.Get<AgentService>().CreateTokenAsync("My agent", cap, TimeSpan.FromDays(30));

    /// <summary>Runs SQL as the harness user, past the services (row-level security still applies).</summary>
    private async Task<int> RawAsync(FormattableString sql)
    {
        await using var db = await H.OpenDbAsync();
        db.SetSessionUser(H.UserId, isAdmin: false);
        return await db.Database.ExecuteSqlAsync(sql);
    }

    [Fact]
    public async Task An_administrator_can_delete_a_universe_whose_agent_access_was_asked_for_A_4_W_14_3()
    {
        var u = await ApprovedUniverseAsync();
        H.Tick();
        await H.Get<AgentService>().TurnOffAsync(u.Id); // history rows as well as the current one

        await using (var admin = await AdminAsync())
        {
            await admin.Universes.DeleteAsync(u.Id);
        }

        await using var db = H.OpenAdminDb();
        Assert.False(await db.Universes.AnyAsync(x => x.Id == u.Id));
        Assert.False(await db.Set<UniverseAgentAccess>().AnyAsync(x => x.UniverseId == u.Id));
    }

    [Fact]
    public async Task A_user_cannot_take_back_a_revoke_raise_the_cap_or_extend_their_own_token_past_the_service_W_14_2()
    {
        var token = (await TokenAsync(UniverseRole.Viewer)).Info;
        var far = token.ExpiresAt.AddDays(300);

        await Assert.ThrowsAnyAsync<Exception>(() => RawAsync($"UPDATE \"AgentTokens\" SET \"RoleCap\" = 2 WHERE \"Id\" = {token.Id}"));
        await Assert.ThrowsAnyAsync<Exception>(() => RawAsync($"UPDATE \"AgentTokens\" SET \"ExpiresAt\" = {far} WHERE \"Id\" = {token.Id}"));
        await Assert.ThrowsAnyAsync<Exception>(() => RawAsync($"UPDATE \"AgentTokens\" SET \"Name\" = 'Renamed' WHERE \"Id\" = {token.Id}"));

        await using (var admin = await AdminAsync())
        {
            await admin.Agents.RevokeTokenAsync(token.Id); // an administrator still revokes anyone's
        }

        await Assert.ThrowsAnyAsync<Exception>(() => RawAsync($"UPDATE \"AgentTokens\" SET \"RevokedAt\" = NULL, \"RevokedBy\" = NULL WHERE \"Id\" = {token.Id}"));
        var row = Assert.Single(await H.Get<AgentService>().ListTokensAsync());
        Assert.Equal((UniverseRole.Viewer, token.ExpiresAt, _adminId), (row.RoleCap, row.ExpiresAt, (await RevokedByAsync(token.Id))));
        Assert.NotNull(row.RevokedAt);

        var mine = (await TokenAsync()).Info;
        await H.Get<AgentService>().RevokeTokenAsync(mine.Id); // and its user revokes their own
        Assert.Equal(H.UserId, await RevokedByAsync(mine.Id));
    }

    private async Task<Guid?> RevokedByAsync(Guid tokenId)
    {
        await using var db = H.OpenAdminDb();
        return await db.Set<AgentToken>().Where(t => t.Id == tokenId).Select(t => t.RevokedBy).SingleAsync();
    }

    [Fact]
    public async Task A_new_token_is_capped_at_Editor_and_a_year_past_the_service_W_14_2()
    {
        var now = H.Now;
        Task Insert(int cap, DateTime expires) => RawAsync($"""
            INSERT INTO "AgentTokens" ("Id", "UserId", "Name", "TokenHash", "RoleCap", "CreatedAt", "ExpiresAt")
            VALUES ({Guid.CreateVersion7()}, {H.UserId}, 'Raw', {Guid.NewGuid().ToString("N")}, {cap}, {now}, {expires})
            """);

        await Assert.ThrowsAnyAsync<Exception>(() => Insert((int)UniverseRole.Owner, now.AddDays(1)));
        await Assert.ThrowsAnyAsync<Exception>(() => Insert((int)UniverseRole.None, now.AddDays(1)));
        await Assert.ThrowsAnyAsync<Exception>(() => Insert((int)UniverseRole.Editor, now.AddYears(50)));
        await Assert.ThrowsAnyAsync<Exception>(() => Insert((int)UniverseRole.Editor, now));
        await Insert((int)UniverseRole.Editor, now.AddDays(366));
    }

    [Fact]
    public async Task Token_names_are_only_for_tokens_seen_in_a_universe_the_caller_reads_W_14_6()
    {
        var u = await ApprovedUniverseAsync();
        var used = (await TokenAsync()).Info.Id;
        var unused = (await H.Get<AgentService>().CreateTokenAsync("Secret project bot", UniverseRole.Viewer, TimeSpan.FromDays(1))).Info.Id;
        await using (var agent = H.AsAgent(H.UserId, used))
        {
            await agent.Nodes.CreateAsync(u.Root, u.Types["topic"], "By the agent");
        }

        var viewerId = await H.NewUserAsync("Viewer");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, viewerId, UniverseRole.Viewer);
        await using (var viewer = H.As(viewerId))
        {
            var names = await viewer.Agents.GetTokenNamesAsync(u.Id, [used, unused]);
            Assert.Equal(["My agent"], names.Values); // the unused token's name isn't theirs to see
        }

        var strangerId = await H.NewUserAsync("Stranger");
        await using (var stranger = H.As(strangerId))
        {
            await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => stranger.Agents.GetTokenNamesAsync(u.Id, [used]));
        }

        Assert.Equal(2, (await H.Get<AgentService>().GetTokenNamesAsync(u.Id, [used, unused])).Count); // the caller's own tokens
    }

    [Fact]
    public async Task Transferring_ownership_turns_agent_access_off_W_14_3()
    {
        var u = await ApprovedUniverseAsync();
        var newOwner = await H.NewUserAsync("New owner");
        H.Tick();
        await H.Get<SharingService>().TransferOwnershipAsync(u.Id, newOwner, keepManagerAccess: false);

        await using var them = H.As(newOwner);
        Assert.Equal(AgentAccessState.Off, (await them.Agents.GetStateAsync(u.Id)).State);
        var latest = (await them.Agents.GetHistoryAsync(u.Id))[0];
        Assert.Equal((AgentAccessState.Off, H.UserId), (latest.State, latest.By));

        // An administrator handing it on does the same.
        await them.Agents.RequestAsync(u.Id);
        await using var admin = await AdminAsync();
        await admin.Agents.ApproveAsync(u.Id);
        H.Tick();
        await admin.Sharing.TransferOwnershipAsync(u.Id, H.UserId, keepManagerAccess: false);
        Assert.Equal(AgentAccessState.Off, (await H.Get<AgentService>().GetStateAsync(u.Id)).State);
    }

    [Fact]
    public async Task An_agent_never_uses_its_users_administrator_rights_W_14_4()
    {
        var u = await ApprovedUniverseAsync();
        Guid token;
        await using (var admin = await AdminAsync())
        {
            token = (await admin.Agents.CreateTokenAsync("Admin's agent", UniverseRole.Editor, TimeSpan.FromDays(1))).Info.Id;
        }

        var structure = await H.Get<TemplateService>().GetStructureAsync(BuiltInTemplates.TrwEdit3ClassicId);
        await using var agent = H.AsAgent(_adminId, token, userIsServerAdmin: true);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Universes.DeleteAsync(u.Id));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Get<StructureService>().GetAsync(u.Id));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Get<TemplateService>().ListAllAsync());
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Get<ImportService>().ImportAsync(
            new HistoryImport("Imported", "", structure, H.Now, null, [], [])));
    }
}
