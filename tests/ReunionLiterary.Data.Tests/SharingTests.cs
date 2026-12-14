using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Sharing on the server (W-03, A.2). These run on PostgreSQL only: the access tables aren't in the SQLite model (A.10).
/// </summary>
public sealed class SharingTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    private static async Task<UniverseAccessDeniedException> DeniedAsync(Func<Task> action) =>
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(action);

    private async Task<UniverseRole?> RowAsync(Guid userId, Guid universeId)
    {
        await using var db = H.OpenAdminDb();
        return await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UserId == userId && r.UniverseId == universeId)
            .Select(r => (UniverseRole?)r.Role).SingleOrDefaultAsync();
    }

    [Fact]
    public async Task A_new_universe_gives_its_owner_an_Owner_row_in_the_same_transaction_A_2()
    {
        var u = await H.CreateClassicAsync();
        Assert.Equal(UniverseRole.Owner, await RowAsync(H.UserId, u.Id));
        Assert.Equal(UniverseRole.Owner, u.Summary.Role);
    }

    [Fact]
    public async Task A_stranger_cannot_see_a_private_universe_W_03_10()
    {
        var u = await H.CreateClassicAsync();
        var stranger = await H.NewUserAsync("Stranger");
        await using var them = H.As(stranger);

        Assert.Empty(await them.Universes.ListAsync());
        await DeniedAsync(() => them.Universes.GetAsync(u.Id));
        // Under row-level security the stranger cannot even see the node: not found, which says no more than denied does.
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => them.Nodes.CreateAsync(u.Root, u.Types["series"]));
        Assert.True(refused is UniverseAccessDeniedException or DataException { Code: DataErrorCode.NotFound }, refused.ToString());
    }

    [Fact]
    public async Task The_list_has_only_readable_universes_with_the_users_role_W_03_10()
    {
        var mine = await H.CreateClassicAsync("Mine");
        var friend = await H.NewUserAsync("Friend");
        await using var theirs = H.As(friend);
        var shared = await theirs.Universes.CreateFromTemplateAsync(ReunionLiterary.Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Shared");
        await theirs.Universes.CreateFromTemplateAsync(ReunionLiterary.Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Theirs only");
        await theirs.Sharing.SetGrantAsync(shared.Id, GrantAudienceType.User, H.UserId, UniverseRole.Editor);

        var list = await H.Universes.ListAsync();
        Assert.Equal(["Mine", "Shared"], list.Select(x => x.Name));
        Assert.Equal(UniverseRole.Owner, list.Single(x => x.Id == mine.Id).Role);
        Assert.Equal(UniverseRole.Editor, list.Single(x => x.Name == "Shared").Role);
    }

    [Fact]
    public async Task Roles_limit_what_a_user_can_do_W_03_2()
    {
        var u = await H.CreateClassicAsync();
        var viewer = await H.NewUserAsync("Viewer");
        var editor = await H.NewUserAsync("Editor");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, viewer, UniverseRole.Viewer);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, editor, UniverseRole.Editor);

        await using var asViewer = H.As(viewer);
        await using var asEditor = H.As(editor);
        Assert.Equal(u.Id, (await asViewer.Universes.GetAsync(u.Id)).Id);
        await DeniedAsync(() => asViewer.Nodes.CreateAsync(u.Root, u.Types["series"]));
        await asEditor.Nodes.CreateAsync(u.Root, u.Types["series"]);

        // Neither can change sharing: that needs Manager.
        await DeniedAsync(() => asEditor.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer));
        await DeniedAsync(() => asViewer.Sharing.GetSharingAsync(u.Id));
    }

    [Fact]
    public async Task A_group_grant_reaches_current_and_future_members_and_leaving_removes_it_W_03_3()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        var alice = await H.NewUserAsync("Alice");
        var bob = await H.NewUserAsync("Bob");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var family = await asAdmin.Groups.CreateAsync("Family");
        await asAdmin.Groups.AddMemberAsync(family.Id, H.UserId);
        await asAdmin.Groups.AddMemberAsync(family.Id, alice);

        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, family.Id, UniverseRole.Editor);
        Assert.Equal(UniverseRole.Editor, await RowAsync(alice, u.Id));
        Assert.Null(await RowAsync(bob, u.Id));

        await asAdmin.Groups.AddMemberAsync(family.Id, bob); // a future member
        Assert.Equal(UniverseRole.Editor, await RowAsync(bob, u.Id));

        await asAdmin.Groups.RemoveMemberAsync(family.Id, alice);
        Assert.Null(await RowAsync(alice, u.Id));
        Assert.Equal(UniverseRole.Editor, await RowAsync(bob, u.Id));
    }

    [Fact]
    public async Task A_user_grant_overrides_the_group_and_survives_leaving_it_W_03_4()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        var kid = await H.NewUserAsync("Kid2");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var family = await asAdmin.Groups.CreateAsync("Family");
        await asAdmin.Groups.AddMemberAsync(family.Id, H.UserId);
        await asAdmin.Groups.AddMemberAsync(family.Id, kid);

        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, family.Id, UniverseRole.Editor);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Viewer);
        Assert.Equal(UniverseRole.Viewer, await RowAsync(kid, u.Id));

        await asAdmin.Groups.RemoveMemberAsync(family.Id, kid);
        Assert.Equal(UniverseRole.Viewer, await RowAsync(kid, u.Id));
    }

    [Fact]
    public async Task A_blocking_user_grant_removes_all_access_W_03_4()
    {
        var u = await H.CreateClassicAsync();
        var kid = await H.NewUserAsync("Kid");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Editor);
        Assert.Equal(UniverseRole.Editor, await RowAsync(kid, u.Id));

        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.None);
        Assert.Null(await RowAsync(kid, u.Id));
        await using var asKid = H.As(kid);
        await DeniedAsync(() => asKid.Universes.GetAsync(u.Id));
    }

    [Fact]
    public async Task Everyone_includes_accounts_made_later_W_03_3()
    {
        H.User.IsServerAdmin = true; // inviting someone with no group is for administrators (W-02.4)
        var u = await H.CreateClassicAsync();
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);

        var (token, _) = InviteService.NewToken();
        var made = await H.Invites().CreateInviteAsync();
        Assert.NotEqual(token, made.Token);
        var claimed = await H.Invites().ClaimAsync(made.Token);
        Assert.NotNull(claimed);
        var newcomer = Guid.CreateVersion7(H.Now);
        await H.Invites().CompleteInviteAsync(claimed, newcomer, "Newcomer", creatorIsServerAdmin: true);

        Assert.Equal(UniverseRole.Viewer, await RowAsync(newcomer, u.Id));
    }

    [Fact]
    public async Task Removing_a_grant_falls_back_to_what_else_applies_W_03_4()
    {
        var u = await H.CreateClassicAsync();
        var kid = await H.NewUserAsync("Kid");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);
        var own = await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Manager);
        Assert.Equal(UniverseRole.Manager, await RowAsync(kid, u.Id));

        await H.Sharing().RemoveGrantAsync(u.Id, own.Id);
        Assert.Equal(UniverseRole.Viewer, await RowAsync(kid, u.Id));
    }

    [Fact]
    public async Task Changing_a_grant_closes_the_old_row_and_keeps_the_history_W_03_6()
    {
        var u = await H.CreateClassicAsync();
        var kid = await H.NewUserAsync("Kid");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Viewer);
        H.Tick();
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Editor);

        var history = await H.Sharing().GetHistoryAsync(u.Id);
        Assert.Equal([UniverseRole.Editor, UniverseRole.Viewer], history.Select(h => h.Role));
        Assert.Null(history[0].ValidTo);
        Assert.Equal(history[0].ValidFrom, history[1].ValidTo);
        Assert.Single((await H.Sharing().GetSharingAsync(u.Id)).Grants);
    }

    [Fact]
    public async Task A_server_admin_sees_metadata_but_not_content_until_a_recorded_self_grant_W_03_6()
    {
        var u = await H.CreateClassicAsync("Secret saga");
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);

        var listed = Assert.Single(await asAdmin.Admin.ListUniversesAsync());
        Assert.Equal(u.Id, listed.Id);
        Assert.Equal("Secret saga", listed.AdminLabel); // the label the owner chose (Q-12), not read from content
        await DeniedAsync(() => asAdmin.Universes.GetAsync(u.Id));
        Assert.Empty(await asAdmin.Universes.ListAsync());

        var grant = await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.User, admin, UniverseRole.Viewer);
        Assert.True(grant.IsAdminSelfGrant);
        Assert.Equal(u.Id, (await asAdmin.Universes.GetAsync(u.Id)).Id);
        Assert.Contains(await asAdmin.Admin.GetGrantLogAsync(), g => g.IsAdminSelfGrant && g.AudienceId == admin);
    }

    [Fact]
    public async Task An_admin_granting_someone_else_is_not_a_self_grant_W_03_6()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        var kid = await H.NewUserAsync("Kid");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var grant = await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Viewer);
        Assert.False(grant.IsAdminSelfGrant);
    }

    [Fact]
    public async Task Only_admins_can_use_the_admin_tools_W_03_7()
    {
        var kid = await H.NewUserAsync("Kid");
        await using var asKid = H.As(kid);
        await DeniedAsync(() => asKid.Admin.ListUniversesAsync());
        await DeniedAsync(() => asKid.Admin.GetGrantLogAsync());
        await DeniedAsync(() => asKid.Groups.CreateAsync("Mine"));
        await DeniedAsync(() => asKid.Invites.CreatePasswordResetAsync(H.UserId));
    }

    [Fact]
    public async Task Transferring_ownership_makes_the_new_owner_Owner_and_keeps_the_old_one_as_Manager_W_03_1()
    {
        var u = await H.CreateClassicAsync();
        var heir = await H.NewUserAsync("Heir");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, heir, UniverseRole.Viewer);

        await H.Sharing().TransferOwnershipAsync(u.Id, heir);

        Assert.Equal(UniverseRole.Owner, await RowAsync(heir, u.Id));
        Assert.Equal(UniverseRole.Manager, await RowAsync(H.UserId, u.Id));
        Assert.Equal(heir, (await H.Universes.GetAsync(u.Id)).OwnerUserId);

        // The old owner can't hand it on again, nor delete or archive it.
        await DeniedAsync(() => H.Sharing().TransferOwnershipAsync(u.Id, H.UserId));
        await DeniedAsync(() => H.Universes.ArchiveAsync(u.Id));
    }

    [Fact]
    public async Task Only_the_owner_or_an_admin_can_transfer_ownership_W_03_1()
    {
        var u = await H.CreateClassicAsync();
        var manager = await H.NewUserAsync("Manager");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, manager, UniverseRole.Manager);
        await using var asManager = H.As(manager);
        await DeniedAsync(() => asManager.Sharing.TransferOwnershipAsync(u.Id, manager));
    }

    [Fact]
    public async Task Losing_access_is_announced_after_the_commit_W_03_8()
    {
        var u = await H.CreateClassicAsync();
        var kid = await H.NewUserAsync("Kid");
        var grant = await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Editor);
        var seen = new List<AccessChange>();
        H.Get<AccessEvents>().Changed += seen.AddRange;

        await H.Sharing().RemoveGrantAsync(u.Id, grant.Id);

        var change = Assert.Single(seen);
        Assert.Equal((u.Id, kid, UniverseRole.Editor, UniverseRole.None), (change.UniverseId, change.UserId, change.OldRole, change.NewRole));
        Assert.True(change.IsReduction);
    }

    [Fact]
    public async Task A_group_can_only_be_used_by_its_members_unless_the_caller_is_an_admin_W_03_5()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var others = await asAdmin.Groups.CreateAsync("Not mine");

        await DeniedAsync(() => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, others.Id, UniverseRole.Viewer));
        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, others.Id, UniverseRole.Viewer);
    }

    [Fact]
    public async Task Sharing_with_everyone_can_be_turned_off_W_03_5()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        await asAdmin.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowEveryoneSharing, false);

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer));
        await DeniedAsync(() => H.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowEveryoneSharing, true));
    }

    [Fact]
    public async Task Invalid_grants_are_refused_A_2()
    {
        var u = await H.CreateClassicAsync();
        var kid = await H.NewUserAsync("Kid");
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Owner));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.None));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, H.UserId, UniverseRole.Viewer));
        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, Guid.CreateVersion7(), UniverseRole.Viewer));
    }

    [Fact]
    public async Task The_explainer_says_where_a_role_comes_from_W_03_7()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        var kid = await H.NewUserAsync("Kid2");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var family = await asAdmin.Groups.CreateAsync("Family");
        await asAdmin.Groups.AddMemberAsync(family.Id, H.UserId);
        await asAdmin.Groups.AddMemberAsync(family.Id, kid);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, family.Id, UniverseRole.Editor);

        var viaGroup = await H.Sharing().ExplainAsync(u.Id, kid);
        Assert.Equal((UniverseRole.Editor, AccessSource.GroupGrant), (viaGroup.Role, viaGroup.Source));
        Assert.Contains(viaGroup.Lines, l => l.Contains("Family", StringComparison.Ordinal));

        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Viewer);
        var overridden = await H.Sharing().ExplainAsync(u.Id, kid);
        Assert.Equal((UniverseRole.Viewer, AccessSource.UserGrant), (overridden.Role, overridden.Source));
        Assert.Contains(overridden.Lines, l => l.Contains("overrides", StringComparison.Ordinal));

        Assert.Equal(AccessSource.Owner, (await H.Sharing().ExplainAsync(u.Id, H.UserId)).Source);
    }

    [Fact]
    public async Task The_recompute_agrees_with_the_rule_for_every_user_A_2()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var family = await asAdmin.Groups.CreateAsync("Family");
        var club = await asAdmin.Groups.CreateAsync("Club");
        var users = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            users.Add(await H.NewUserAsync($"User {i}"));
        }

        await asAdmin.Groups.AddMemberAsync(family.Id, H.UserId);
        await asAdmin.Groups.AddMemberAsync(club.Id, H.UserId);
        await asAdmin.Groups.AddMemberAsync(family.Id, users[0]);
        await asAdmin.Groups.AddMemberAsync(family.Id, users[1]);
        await asAdmin.Groups.AddMemberAsync(club.Id, users[1]);
        await asAdmin.Groups.AddMemberAsync(club.Id, users[2]);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, family.Id, UniverseRole.Viewer);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, club.Id, UniverseRole.Manager);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, users[1], UniverseRole.Editor);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, users[2], UniverseRole.None);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);
        await asAdmin.Groups.RemoveMemberAsync(club.Id, users[1]);

        await using var db = H.OpenAdminDb();
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Current().Where(g => g.UniverseId == u.Id).ToListAsync();
        var entries = grants.Select(g => new GrantEntry(g.AudienceType, g.AudienceId, g.Role)).ToList();
        var memberships = await db.Set<GroupMembership>().AsNoTracking().Current().ToListAsync();
        var rows = await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UniverseId == u.Id).ToDictionaryAsync(r => r.UserId, r => r.Role);

        foreach (var user in await db.Users.AsNoTracking().Select(x => x.Id).ToListAsync())
        {
            var groups = memberships.Where(m => m.UserId == user).Select(m => m.GroupId).ToHashSet();
            var expected = AccessRules.Effective(H.UserId, user, entries, groups).Role;
            Assert.Equal(expected, rows.GetValueOrDefault(user, UniverseRole.None));
        }
    }

    [Fact]
    public async Task An_invite_can_be_used_once_and_expires_W_02_4()
    {
        H.User.IsServerAdmin = true; // inviting someone with no group is for administrators (W-02.4)
        var made = await H.Invites().CreateInviteAsync(lifetime: TimeSpan.FromHours(1));
        Assert.NotNull(await H.Invites().PeekAsync(made.Token));
        Assert.Null(await H.Invites().PeekAsync("not-a-token"));

        Assert.NotNull(await H.Invites().ClaimAsync(made.Token));
        Assert.Null(await H.Invites().ClaimAsync(made.Token));
        Assert.Null(await H.Invites().PeekAsync(made.Token));

        var later = await H.Invites().CreateInviteAsync(lifetime: TimeSpan.FromHours(1));
        H.Tick(TimeSpan.FromHours(2));
        Assert.Null(await H.Invites().ClaimAsync(later.Token));
    }

    [Fact]
    public async Task Only_a_hash_of_the_token_is_stored_W_02_4()
    {
        H.User.IsServerAdmin = true; // inviting someone with no group is for administrators (W-02.4)
        var made = await H.Invites().CreateInviteAsync();
        await using var db = H.OpenAdminDb();
        var stored = await db.Set<Invite>().AsNoTracking().SingleAsync();
        Assert.NotEqual(made.Token, stored.TokenHash);
        Assert.Equal(InviteService.Hash(made.Token), stored.TokenHash);
    }

    [Fact]
    public async Task Redeeming_an_invite_joins_the_groups_and_their_universes_W_02_4()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var family = await asAdmin.Groups.CreateAsync("Family");
        await asAdmin.Groups.AddMemberAsync(family.Id, H.UserId);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, family.Id, UniverseRole.Editor);

        var made = await asAdmin.Invites.CreateInviteAsync([new GroupAssignment(family.Id, GroupRole.Member)]);
        var claimed = await H.Invites().ClaimAsync(made.Token);
        var newcomer = Guid.CreateVersion7(H.Now);
        await H.Invites().CompleteInviteAsync(claimed!, newcomer, "Newcomer", creatorIsServerAdmin: true);

        Assert.Equal(UniverseRole.Editor, await RowAsync(newcomer, u.Id));
        await using var asNewcomer = H.As(newcomer);
        Assert.Single(await asNewcomer.Universes.ListAsync());
        await using var db = H.OpenAdminDb();
        Assert.Equal(newcomer, (await db.Set<Invite>().AsNoTracking().SingleAsync()).UsedBy);
    }

    [Fact]
    public async Task A_group_admin_invites_only_into_their_own_groups_as_members_W_02_4()
    {
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var mine = await asAdmin.Groups.CreateAsync("Mine");
        var other = await asAdmin.Groups.CreateAsync("Other");
        await asAdmin.Groups.AddMemberAsync(mine.Id, H.UserId, GroupRole.GroupAdmin);

        await H.Invites().CreateInviteAsync([new GroupAssignment(mine.Id, GroupRole.Member)]);
        await DeniedAsync(() => H.Invites().CreateInviteAsync([new GroupAssignment(other.Id, GroupRole.Member)]));
        await DeniedAsync(() => H.Invites().CreateInviteAsync([new GroupAssignment(mine.Id, GroupRole.GroupAdmin)]));
        await DeniedAsync(() => H.Invites().CreateInviteAsync());
    }

    [Fact]
    public async Task Group_admins_manage_their_group_and_members_leave_freely_W_02_3()
    {
        var admin = await H.NewUserAsync("Admin");
        var kid = await H.NewUserAsync("Kid");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        var club = await asAdmin.Groups.CreateAsync("Club");
        await asAdmin.Groups.AddMemberAsync(club.Id, H.UserId, GroupRole.GroupAdmin);

        await H.Get<GroupService>().AddMemberAsync(club.Id, kid);
        Assert.Equal(2, (await H.Get<GroupService>().GetMembersAsync(club.Id)).Count);
        await DeniedAsync(() => H.Get<GroupService>().AddMemberAsync(club.Id, kid, GroupRole.GroupAdmin));

        await using var asKid = H.As(kid);
        await DeniedAsync(() => asKid.Groups.GetMembersAsync(club.Id));
        await DeniedAsync(() => asKid.Groups.AddMemberAsync(club.Id, admin));
        await asKid.Groups.RemoveMemberAsync(club.Id, kid);
        Assert.Single(await H.Get<GroupService>().GetMembersAsync(club.Id));
    }

    [Fact]
    public async Task A_user_cannot_be_retired_while_they_own_a_universe_W_02_6()
    {
        var owner = await H.NewUserAsync("Owner");
        var admin = await H.NewUserAsync("Admin");
        await using var asOwner = H.As(owner);
        var universe = await asOwner.Universes.CreateFromTemplateAsync(ReunionLiterary.Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Theirs");
        await using var asAdmin = H.As(admin, isServerAdmin: true);

        await AssertFailsAsync(DataErrorCode.Invalid, () => asAdmin.Admin.RetireUserAsync(owner));

        await asAdmin.Sharing.TransferOwnershipAsync(universe.Id, admin, keepManagerAccess: false);
        await asAdmin.Admin.RetireUserAsync(owner);
        Assert.Null(await RowAsync(owner, universe.Id));
    }

    [Fact]
    public async Task Duplicate_group_names_are_refused_A_2()
    {
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        await asAdmin.Groups.CreateAsync("Family");
        await AssertFailsAsync(DataErrorCode.Invalid, () => asAdmin.Groups.CreateAsync("Family"));
    }
}

internal static class SharingHarnessExtensions
{
    public static SharingService Sharing(this DataHarness h) => h.Get<SharingService>();

    public static InviteService Invites(this DataHarness h) => h.Get<InviteService>();
}
