using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Agent access (W-14): tokens, the two switches, the Editor cap, the edit source, unwind and purge. PostgreSQL only (the server has
/// agents), run as the production role so row-level security applies (A.11).
/// </summary>
public sealed class AgentAccessTests(PostgresServer server) : DataTestBase(server.AsAppRole)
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

    private async Task AllowAgentsAsync(bool allow = true)
    {
        await using var admin = await AdminAsync();
        await admin.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, allow);
    }

    /// <summary>The harness user owns a universe; agents are allowed on the server and approved for it.</summary>
    private async Task<ClassicUniverse> ApprovedUniverseAsync()
    {
        await AllowAgentsAsync();
        var u = await H.CreateClassicAsync("Agents welcome");
        await H.Get<AgentService>().RequestAsync(u.Id);
        await using var admin = await AdminAsync();
        await admin.Agents.ApproveAsync(u.Id);
        return u;
    }

    private async Task<Guid> TokenAsync(UniverseRole cap = UniverseRole.Editor, Guid? userId = null)
    {
        if (userId is { } other)
        {
            await using var them = H.As(other);
            return (await them.Agents.CreateTokenAsync("Their agent", cap, TimeSpan.FromDays(30))).Info.Id;
        }

        return (await H.Get<AgentService>().CreateTokenAsync("My agent", cap, TimeSpan.FromDays(30))).Info.Id;
    }

    private static async Task<DataException> FailsAsync(DataErrorCode code, Func<Task> action)
    {
        var ex = await Assert.ThrowsAsync<DataException>(action);
        Assert.Equal(code, ex.Code);
        return ex;
    }

    [Fact]
    public async Task An_agent_has_its_users_role_but_never_more_than_Editor_W_14_4()
    {
        var u = await ApprovedUniverseAsync();
        await using var owners = H.AsAgent(H.UserId, await TokenAsync());
        Assert.Equal(UniverseRole.Editor, (await owners.Universes.GetAsync(u.Id)).Role);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => owners.Settings.SetSettingAsync(u.Id, "WordsPerPage", "300"));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => owners.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer));

        await using var reader = H.AsAgent(H.UserId, await TokenAsync(UniverseRole.Viewer));
        Assert.Equal(UniverseRole.Viewer, (await reader.Universes.GetAsync(u.Id)).Role);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => reader.Nodes.CreateAsync(u.Root, u.Types["topic"]));

        var viewerId = await H.NewUserAsync("Viewer");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, viewerId, UniverseRole.Viewer);
        await using var viewers = H.AsAgent(viewerId, await TokenAsync(UniverseRole.Editor, viewerId));
        Assert.Equal(UniverseRole.Viewer, (await viewers.Universes.GetAsync(u.Id)).Role); // the token's cap never raises its user
    }

    [Fact]
    public async Task An_agent_gets_nothing_until_the_server_allows_agents_and_an_administrator_approves_W_14_3()
    {
        var u = await H.CreateClassicAsync();
        var token = await TokenAsync();
        await using var agent = H.AsAgent(H.UserId, token);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Universes.GetAsync(u.Id));

        await FailsAsync(DataErrorCode.Invalid, () => H.Get<AgentService>().RequestAsync(u.Id)); // server switch off
        await AllowAgentsAsync();
        await H.Get<AgentService>().RequestAsync(u.Id);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Universes.GetAsync(u.Id)); // asked, not approved
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Get<AgentService>().ApproveAsync(u.Id)); // the owner can't approve

        await using (var admin = await AdminAsync())
        {
            await admin.Agents.ApproveAsync(u.Id);
        }

        Assert.Equal(["Test Universe"], (await agent.Universes.ListAsync()).Select(x => x.Name));

        await AllowAgentsAsync(false);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Universes.GetAsync(u.Id));
        Assert.Empty(await agent.Universes.ListAsync());

        await AllowAgentsAsync();
        await agent.Universes.GetAsync(u.Id);
        await H.Get<AgentService>().TurnOffAsync(u.Id); // no approval needed to turn it off
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Universes.GetAsync(u.Id));
        Assert.Equal(
            [AgentAccessState.Off, AgentAccessState.Approved, AgentAccessState.Requested],
            (await H.Get<AgentService>().GetHistoryAsync(u.Id)).Select(c => c.State));
    }

    [Fact]
    public async Task A_Manager_cannot_write_an_approval_past_the_service_A_11()
    {
        var u = await H.CreateClassicAsync();
        await AllowAgentsAsync();
        await using var db = await H.OpenDbAsync();
        db.SetSessionUser(H.UserId, isAdmin: false);
        db.Set<UniverseAgentAccess>().Add(new UniverseAgentAccess
        {
            Id = Guid.CreateVersion7(), UniverseId = u.Id, State = AgentAccessState.Approved, ValidFrom = H.Now, EditedBy = H.UserId,
        });
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_revoked_or_expired_token_stops_the_next_call_W_14_2()
    {
        var u = await ApprovedUniverseAsync();
        var created = await H.Get<AgentService>().CreateTokenAsync("Short", UniverseRole.Editor, TimeSpan.FromHours(1));
        Assert.StartsWith(AgentService.TokenPrefix, created.Token);
        Assert.Equal(created.Info.Id, (await H.Get<AgentService>().SignInAsync(created.Token))!.TokenId);
        Assert.Null(await H.Get<AgentService>().SignInAsync(created.Token + "x"));
        Assert.Null(await H.Get<AgentService>().SignInAsync("rla_nothing"));

        await using var agent = H.AsAgent(H.UserId, created.Info.Id);
        await agent.Universes.GetAsync(u.Id);
        H.Tick(TimeSpan.FromHours(2));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Universes.GetAsync(u.Id));
        Assert.Null(await H.Get<AgentService>().SignInAsync(created.Token));

        var other = await TokenAsync();
        await using var second = H.AsAgent(H.UserId, other);
        await second.Universes.GetAsync(u.Id);
        await H.Get<AgentService>().RevokeTokenAsync(other);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => second.Universes.GetAsync(u.Id));
    }

    [Fact]
    public async Task A_token_is_for_its_own_user_only_W_14_2()
    {
        var u = await ApprovedUniverseAsync();
        var mine = await TokenAsync();
        var otherId = await H.NewUserAsync("Other");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, otherId, UniverseRole.Editor);
        await using var borrowed = H.AsAgent(otherId, mine); // someone else's token never works for them
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => borrowed.Universes.GetAsync(u.Id));

        await using var them = H.As(otherId);
        Assert.Empty(await them.Agents.ListTokensAsync());
        await FailsAsync(DataErrorCode.NotFound, () => them.Agents.RevokeTokenAsync(mine)); // row-level security hides it
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => them.Agents.ListTokensAsync(allUsers: true));
    }

    [Fact]
    public async Task An_agent_cannot_make_tokens_approve_or_undo_W_14_4()
    {
        var u = await ApprovedUniverseAsync();
        await using var agent = H.AsAgent(_adminId, await TokenAsync(UniverseRole.Editor, _adminId), userIsServerAdmin: true);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Agents.CreateTokenAsync("More", UniverseRole.Editor, TimeSpan.FromDays(1)));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Agents.TurnOffAsync(u.Id));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, false));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Unwind.UnwindAsync(u.Id, H.Now));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => agent.Admin.ListUniversesAsync());
    }

    [Fact]
    public async Task An_agents_revisions_name_its_token_and_a_persons_do_not_W_14_6()
    {
        var u = await ApprovedUniverseAsync();
        var token = await TokenAsync();
        await using var agent = H.AsAgent(H.UserId, token);
        var topic = await agent.Nodes.CreateAsync(u.Root, u.Types["topic"], "Agent topic");
        var doc = await agent.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Agent notes");
        var empty = (await agent.Documents.GetAsync(doc.NodeId))!;
        var saved = await agent.Documents.SaveAsync(empty.RevisionId, "<p>From the agent</p>");

        Assert.Equal(token, topic.AgentTokenId);
        Assert.Equal(token, saved.AgentTokenId);
        Assert.Equal(H.UserId, saved.EditedBy);

        H.Tick();
        var mine = await H.Documents.SaveAsync(saved.RevisionId, "<p>From me</p>");
        Assert.Null(mine.AgentTokenId);
        Assert.Equal("My agent", (await H.Get<AgentService>().GetTokenNamesAsync(u.Id, [token]))[token]);
        var activity = Assert.Single(await H.Get<AgentService>().GetActivityAsync(u.Id));
        Assert.Equal((token, 2, 2), (activity.TokenId, activity.NodeRevisions, activity.DocumentRevisions)); // two nodes; the notes' empty document and one save
    }

    [Fact]
    public async Task Unwind_puts_back_what_agents_changed_and_leaves_what_a_person_changed_since_W_14_7()
    {
        var u = await ApprovedUniverseAsync();
        var kept = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Kept");
        var touched = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Original");
        var doc = await H.Nodes.CreateAsync(kept.NodeId, u.Types["planningDocument"], "Notes");
        var docText = await H.Documents.SaveAsync((await H.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>My words</p>");
        var since = H.Tick();

        var token = await TokenAsync();
        await using (var agent = H.AsAgent(H.UserId, token))
        {
            await agent.Nodes.EditAsync(kept.RevisionId, new NodeEdit("Renamed by agent", "", Tag.Default));
            await agent.Nodes.EditAsync(touched.RevisionId, new NodeEdit("Agent name", "", Tag.Default));
            await agent.Documents.SaveAsync(docText.RevisionId, "<p>Agent words</p>");
            await agent.Nodes.CreateAsync(u.Root, u.Types["topic"], "Agent's own");
        }

        H.Tick();
        var current = (await H.Snapshots.GetNodeAsync(touched.NodeId))!;
        await H.Nodes.EditAsync(current.RevisionId, new NodeEdit("Person fixed it", "", Tag.Default)); // a person built on the agent's change
        H.Tick();

        var preview = await H.Get<AgentUnwindService>().UnwindAsync(u.Id, since, preview: true);
        Assert.True(preview.IsPreview);
        Assert.Equal("Renamed by agent", (await H.Snapshots.GetNodeAsync(kept.NodeId))!.Name); // a preview writes nothing

        var result = await H.Get<AgentUnwindService>().UnwindAsync(u.Id, since);
        Assert.Equal((1, 1, 1), (result.ItemsRestored, result.ItemsRemoved, result.DocumentsRestored));
        var skip = Assert.Single(result.Skipped);
        Assert.Equal((touched.NodeId, UnwindSkipReason.ChangedByAPerson), (skip.NodeId, skip.Reason));

        Assert.Equal("Kept", (await H.Snapshots.GetNodeAsync(kept.NodeId))!.Name);
        Assert.Equal("Person fixed it", (await H.Snapshots.GetNodeAsync(touched.NodeId))!.Name);
        Assert.Equal("<p>My words</p>", (await H.Documents.GetAsync(doc.NodeId))!.ContentHtml);
        var children = await H.Snapshots.GetChildrenAsync(u.Root);
        Assert.DoesNotContain(children, c => c.Name == "Agent's own" && !c.IsDeleted);

        var again = await H.Get<AgentUnwindService>().UnwindAsync(u.Id, since); // already undone: nothing more to do
        Assert.Equal((0, 0, 0), (again.ItemsRestored, again.ItemsRemoved, again.DocumentsRestored));
    }

    [Fact]
    public async Task Unwind_can_cover_documents_only_W_14_7()
    {
        var u = await ApprovedUniverseAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var doc = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Notes");
        var text = await H.Documents.SaveAsync((await H.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>Mine</p>");
        var since = H.Tick();
        await using (var agent = H.AsAgent(H.UserId, await TokenAsync()))
        {
            await agent.Nodes.EditAsync(topic.RevisionId, new NodeEdit("Agent topic", "", Tag.Default));
            await agent.Documents.SaveAsync(text.RevisionId, "<p>Agent</p>");
        }

        H.Tick();
        var result = await H.Get<AgentUnwindService>().UnwindAsync(u.Id, since, UnwindScope.DocumentsOnly);
        Assert.Equal((0, 1), (result.ItemsRestored, result.DocumentsRestored));
        Assert.Equal("Agent topic", (await H.Snapshots.GetNodeAsync(topic.NodeId))!.Name);
        Assert.Equal("<p>Mine</p>", (await H.Documents.GetAsync(doc.NodeId))!.ContentHtml);
    }

    [Fact]
    public async Task Purge_deletes_agent_revisions_for_good_after_an_unwind_and_keeps_history_whole_W_14_7()
    {
        var u = await ApprovedUniverseAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var before = H.Tick();
        var since = H.Tick();
        var token = await TokenAsync();
        await using (var agent = H.AsAgent(H.UserId, token))
        {
            await agent.Nodes.EditAsync(topic.RevisionId, new NodeEdit("Agent topic", "", Tag.Default));
            var made = await agent.Nodes.CreateAsync(u.Root, u.Types["topic"], "Agent's own");
            await agent.Nodes.CreateAsync(made.NodeId, u.Types["planningDocument"], "Agent's notes");
        }

        H.Tick();
        await H.Get<AgentUnwindService>().UnwindAsync(u.Id, since);
        H.Tick();
        var purged = await H.Get<AgentUnwindService>().PurgeAsync(u.Id, since);
        Assert.Equal((2, 0), (purged.Nodes, purged.Skipped));

        await using var db = H.OpenAdminDb();
        Assert.False(await db.NodeRevisions.AnyAsync(r => r.UniverseId == u.Id && r.AgentTokenId != null));
        Assert.False(await db.DocumentRevisions.AnyAsync(r => r.UniverseId == u.Id && r.AgentTokenId != null));
        Assert.Equal("Topic", (await H.Snapshots.GetNodeAsync(topic.NodeId))!.Name);
        Assert.Equal("Topic", (await H.Snapshots.GetNodeAsync(topic.NodeId, before))!.Name);
        Assert.Equal("Topic", (await H.Snapshots.GetNodeAsync(topic.NodeId, since.AddTicks(10)))!.Name); // no gap where the agent's revisions were
        var history = await H.Snapshots.GetHistoryAsync(topic.NodeId);
        Assert.Single(history, h => h.ValidTo is null);
        Assert.Equal(1, await db.Set<AgentPurge>().CountAsync(p => p.UniverseId == u.Id));
    }

    [Fact]
    public async Task Purge_skips_what_a_person_changed_after_the_agent_and_only_the_owner_may_purge_W_14_7()
    {
        var u = await ApprovedUniverseAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var since = H.Tick();
        await using (var agent = H.AsAgent(H.UserId, await TokenAsync()))
        {
            await agent.Nodes.EditAsync(topic.RevisionId, new NodeEdit("Agent topic", "", Tag.Default));
        }

        H.Tick();
        var current = (await H.Snapshots.GetNodeAsync(topic.NodeId))!;
        await H.Nodes.EditAsync(current.RevisionId, new NodeEdit("Person's edit", "", Tag.Default));

        var editorId = await H.NewUserAsync("Editor");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, editorId, UniverseRole.Manager);
        await using (var manager = H.As(editorId))
        {
            await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => manager.Unwind.PurgeAsync(u.Id, since));
        }

        var purged = await H.Get<AgentUnwindService>().PurgeAsync(u.Id, since);
        Assert.Equal((0, 1), (purged.NodeRevisions, purged.Skipped));
        Assert.Equal("Person's edit", (await H.Snapshots.GetNodeAsync(topic.NodeId))!.Name);
    }

    [Fact]
    public async Task Server_settings_for_agent_limits_have_defaults_and_bounds_W_14_8()
    {
        await using var admin = await AdminAsync();
        var settings = admin.Get<ServerSettingsService>();
        Assert.Equal(60, await settings.GetNumberAsync(ServerSettingKeys.AgentCallsPerMinute));
        Assert.Equal(200, await settings.GetNumberAsync(ServerSettingKeys.AgentMaxItems));
        await settings.SetNumberAsync(ServerSettingKeys.AgentMaxItems, 50);
        Assert.Equal(50, await settings.GetNumberAsync(ServerSettingKeys.AgentMaxItems));
        await FailsAsync(DataErrorCode.Invalid, () => settings.SetNumberAsync(ServerSettingKeys.AgentMaxItems, 0));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Get<ServerSettingsService>().SetNumberAsync(ServerSettingKeys.AgentMaxItems, 10));
    }
}
