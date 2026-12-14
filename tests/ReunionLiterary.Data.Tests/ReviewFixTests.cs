using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Postgres;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// What the Phase 6 adversarial review found (audit bypasses, a recompute race, retired accounts, loose policies). They run as the
/// production server does: the owner login that drops to <c>reunion_app</c> on every connection (A.11).
/// </summary>
public sealed class ReviewFixTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    private async Task<UniverseRole?> RowAsync(Guid userId, Guid universeId)
    {
        await using var db = H.OpenAdminDb();
        return await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UserId == userId && r.UniverseId == universeId)
            .Select(r => (UniverseRole?)r.Role).SingleOrDefaultAsync();
    }

    private async Task<UserScope> AdminAsync(string name = "Admin") => H.As(await H.NewUserAsync(name), isServerAdmin: true);

    private async Task EnableEveryoneSharingAsync()
    {
        await using var admin = await AdminAsync("Settings admin");
        await admin.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowEveryoneSharing, true);
    }

    // ---- W-03.6: every way an administrator can raise their own access is audited -----------------------------------------

    [Fact]
    public async Task An_admin_who_becomes_the_owner_is_recorded_as_a_self_grant_W_03_6()
    {
        var u = await H.CreateClassicAsync();
        var adminId = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(adminId, isServerAdmin: true);

        await asAdmin.Sharing.TransferOwnershipAsync(u.Id, adminId);

        var change = Assert.Single(await asAdmin.Sharing.GetOwnerHistoryAsync(u.Id));
        Assert.True(change.IsAdminSelfGrant);
        Assert.Equal(adminId, change.ChangedBy);
        Assert.Equal(UniverseRole.Owner, await RowAsync(adminId, u.Id));
    }

    [Fact]
    public async Task A_transfer_between_ordinary_users_is_recorded_without_the_flag_W_03_1()
    {
        var u = await H.CreateClassicAsync();
        var friend = await H.NewUserAsync("Friend");

        await H.Sharing().TransferOwnershipAsync(u.Id, friend);

        var change = Assert.Single(await H.Sharing().GetOwnerHistoryAsync(u.Id));
        Assert.False(change.IsAdminSelfGrant);
        Assert.Equal("Friend", change.NewOwnerName);
        Assert.Equal("Test User", change.PreviousOwnerName);
    }

    [Fact]
    public async Task An_admin_who_gets_access_through_Everyone_is_flagged_W_03_6()
    {
        var u = await H.CreateClassicAsync();
        await using var asAdmin = await AdminAsync();

        var grant = await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);

        Assert.True(grant.IsAdminSelfGrant);
        Assert.Contains(await asAdmin.Sharing.GetHistoryAsync(u.Id), g => g.IsAdminSelfGrant && g.AudienceType == GrantAudienceType.Everyone);
    }

    [Fact]
    public async Task An_admin_who_gets_access_through_a_group_they_are_in_is_flagged_W_03_6()
    {
        var u = await H.CreateClassicAsync();
        var adminId = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(adminId, isServerAdmin: true);
        var club = await asAdmin.Groups.CreateAsync("Club");
        await asAdmin.Groups.AddMemberAsync(club.Id, adminId); // no access comes of this yet

        var grant = await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, club.Id, UniverseRole.Viewer);

        Assert.True(grant.IsAdminSelfGrant);
        Assert.Equal(UniverseRole.Viewer, await RowAsync(adminId, u.Id));
    }

    [Fact]
    public async Task An_admin_cannot_join_a_group_that_already_has_access_without_the_recorded_grant_W_03_6()
    {
        var u = await H.CreateClassicAsync();
        var adminId = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(adminId, isServerAdmin: true);
        var club = await asAdmin.Groups.CreateAsync("Club");
        await asAdmin.Groups.AddMemberAsync(club.Id, H.UserId);
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Group, club.Id, UniverseRole.Viewer);

        var refused = await Assert.ThrowsAsync<DataException>(() => asAdmin.Groups.AddMemberAsync(club.Id, adminId));

        Assert.Equal(DataErrorCode.Invalid, refused.Code);
        Assert.Null(await RowAsync(adminId, u.Id));
        Assert.DoesNotContain(await asAdmin.Groups.GetMembersAsync(club.Id), m => m.UserId == adminId);
    }

    // ---- A.2: a group's members and its grants change one at a time ---------------------------------------------------------

    private async Task AssertBlocksUntilReleasedAsync(string lockName, Func<Task> operation)
    {
        await using var holder = new NpgsqlConnection(H.AdminConnectionString);
        await holder.OpenAsync();
        await using var tx = await holder.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@name, 0))", holder, tx))
        {
            cmd.Parameters.AddWithValue("name", lockName);
            await cmd.ExecuteNonQueryAsync();
        }

        var attempt = operation();
        await Task.Delay(700);
        Assert.False(attempt.IsCompleted, "The change should wait for the audience's lock.");

        await tx.CommitAsync();
        await attempt.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Changing_a_groups_members_waits_for_the_groups_lock_A_2()
    {
        await using var asAdmin = await AdminAsync();
        var club = await asAdmin.Groups.CreateAsync("Club");
        var member = await H.NewUserAsync("Member");
        await asAdmin.Groups.AddMemberAsync(club.Id, member);

        await AssertBlocksUntilReleasedAsync("reunion:group:" + club.Id.ToString("N"), () => asAdmin.Groups.RemoveMemberAsync(club.Id, member));
        Assert.Empty(await asAdmin.Groups.GetMembersAsync(club.Id));
    }

    [Fact]
    public async Task Giving_a_group_a_grant_waits_for_the_groups_lock_A_2()
    {
        var u = await H.CreateClassicAsync();
        await using var asAdmin = await AdminAsync();
        var club = await asAdmin.Groups.CreateAsync("Club");

        await AssertBlocksUntilReleasedAsync("reunion:group:" + club.Id.ToString("N"),
            () => asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, club.Id, UniverseRole.Viewer));
        Assert.Contains((await asAdmin.Sharing.GetHistoryAsync(u.Id)), g => g.AudienceId == club.Id);
    }

    [Fact]
    public async Task Sharing_with_Everyone_and_adding_an_account_wait_for_the_Everyone_lock_A_2()
    {
        await EnableEveryoneSharingAsync();
        var u = await H.CreateClassicAsync();
        await using var asAdmin = await AdminAsync();

        await AssertBlocksUntilReleasedAsync("reunion:everyone", () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer));

        var leaving = await H.NewUserAsync("Leaving");
        await AssertBlocksUntilReleasedAsync("reunion:everyone", () => asAdmin.Admin.RetireUserAsync(leaving));
    }

    [Fact]
    public async Task A_member_removed_while_the_group_gets_its_first_grant_never_keeps_access_A_2()
    {
        var u = await H.CreateClassicAsync();
        await using var asAdmin = await AdminAsync();

        for (var i = 0; i < 12; i++)
        {
            var club = await asAdmin.Groups.CreateAsync($"Club {i}");
            var member = await H.NewUserAsync($"Member {i}");
            await asAdmin.Groups.AddMemberAsync(club.Id, member);

            // Two administrators' requests at the same moment: the group's first grant, and its member leaving.
            await using var first = await AdminAsync($"Admin a{i}");
            await using var second = await AdminAsync($"Admin b{i}");
            await Task.WhenAll(
                Task.Run(() => first.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, club.Id, UniverseRole.Viewer)),
                Task.Run(() => second.Groups.RemoveMemberAsync(club.Id, member)));

            Assert.Null(await RowAsync(member, u.Id));
        }
    }

    // ---- W-02.6: a removed account gets nothing ----------------------------------------------------------------------------

    [Fact]
    public async Task A_removed_account_can_be_neither_the_new_owner_nor_the_audience_of_a_grant_W_02_6()
    {
        var u = await H.CreateClassicAsync();
        var gone = await H.NewUserAsync("Gone");
        await using var asAdmin = await AdminAsync();
        await asAdmin.Admin.RetireUserAsync(gone);

        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Sharing().TransferOwnershipAsync(u.Id, gone));
        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, gone, UniverseRole.Viewer));
    }

    [Fact]
    public async Task Sharing_with_Everyone_gives_a_removed_account_no_access_again_W_02_6()
    {
        await EnableEveryoneSharingAsync();
        var u = await H.CreateClassicAsync();
        var gone = await H.NewUserAsync("Gone");
        var stays = await H.NewUserAsync("Stays");
        await using var asAdmin = await AdminAsync();
        await asAdmin.Admin.RetireUserAsync(gone);

        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);

        Assert.Equal(UniverseRole.Viewer, await RowAsync(stays, u.Id));
        Assert.Null(await RowAsync(gone, u.Id));
    }

    // ---- W-02.4 / W-02.5: invites and reset links --------------------------------------------------------------------------

    [Fact]
    public async Task A_completed_invite_cannot_be_given_back_W_02_4()
    {
        H.User.IsServerAdmin = true;
        var made = await H.Invites().CreateInviteAsync();
        var claimed = await H.Invites().ClaimAsync(made.Token);
        await H.Invites().CompleteInviteAsync(claimed!, Guid.CreateVersion7(H.Now), "Newcomer", creatorIsServerAdmin: true);

        await H.Invites().ReleaseAsync(claimed!.Id);

        Assert.Null(await H.Invites().ClaimAsync(made.Token));
    }

    [Fact]
    public async Task An_invite_from_a_group_administrator_who_lost_the_role_adds_no_one_W_02_4()
    {
        await using var asAdmin = await AdminAsync();
        var club = await asAdmin.Groups.CreateAsync("Club");
        var host = await H.NewUserAsync("Host");
        await asAdmin.Groups.AddMemberAsync(club.Id, host, GroupRole.GroupAdmin);
        await using var asHost = H.As(host);
        var made = await asHost.Invites.CreateInviteAsync([new GroupAssignment(club.Id, GroupRole.Member)]);

        await asAdmin.Groups.RemoveMemberAsync(club.Id, host); // no longer the group's administrator

        var claimed = await H.Invites().ClaimAsync(made.Token);
        var newcomer = Guid.CreateVersion7(H.Now);
        await H.Invites().CompleteInviteAsync(claimed!, newcomer, "Newcomer", creatorIsServerAdmin: false);
        Assert.DoesNotContain(await asAdmin.Groups.GetMembersAsync(club.Id), m => m.UserId == newcomer);
    }

    [Fact]
    public async Task Expiring_a_users_links_ends_the_reset_links_made_for_them_W_02_5()
    {
        await using var asAdmin = await AdminAsync();
        var target = await H.NewUserAsync("Target");
        var reset = await asAdmin.Invites.CreatePasswordResetAsync(target);

        await asAdmin.Invites.ExpireLinksOfAsync(target);

        Assert.Null(await H.Invites().ClaimAsync(reset.Token));
    }

    // ---- A.11: the policies hold even for a request the app would never make ------------------------------------------------

    private static ReunionDbContext ContextFor(UserScope scope, Guid? userId, bool isAdmin = false)
    {
        var db = scope.Get<IDbContextFactory<ReunionDbContext>>().CreateDbContext();
        db.SetSessionUser(userId, isAdmin);
        return db;
    }

    private static async Task<PostgresException> RefusedAsync(Func<Task> action)
    {
        var ex = await Assert.ThrowsAnyAsync<Exception>(action);
        var postgres = ex as PostgresException ?? ex.InnerException as PostgresException;
        return Assert.IsType<PostgresException>(postgres);
    }

    [Fact]
    public async Task A_member_cannot_promote_their_own_membership_by_raw_SQL_A_11()
    {
        await using var asAdmin = await AdminAsync();
        var club = await asAdmin.Groups.CreateAsync("Club");
        var member = await H.NewUserAsync("Member");
        await asAdmin.Groups.AddMemberAsync(club.Id, member);
        await using var them = H.As(member);
        await using var db = ContextFor(them, member);

        var refused = await RefusedAsync(() => db.Set<GroupMembership>().Where(m => m.UserId == member)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, GroupRole.GroupAdmin)));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task A_closed_grant_cannot_be_reopened_and_a_self_grant_mark_cannot_be_cleared_A_11()
    {
        var u = await H.CreateClassicAsync();
        var adminId = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(adminId, isServerAdmin: true);
        var grant = await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.User, adminId, UniverseRole.Viewer);
        Assert.True(grant.IsAdminSelfGrant);
        await using var db = ContextFor(asAdmin, adminId, isAdmin: true);

        var cleared = await RefusedAsync(() => db.Set<UniverseGrant>().Where(g => g.Id == grant.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.IsAdminSelfGrant, false)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, cleared.SqlState);

        var moved = await RefusedAsync(() => db.Set<UniverseGrant>().Where(g => g.Id == grant.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Role, UniverseRole.Manager)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, moved.SqlState);

        await asAdmin.Sharing.RemoveGrantAsync(u.Id, grant.Id);
        var reopened = await RefusedAsync(() => db.Set<UniverseGrant>().Where(g => g.Id == grant.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.ValidTo, (DateTime?)null)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, reopened.SqlState);
    }

    [Fact]
    public async Task Only_an_administrator_can_insert_a_reset_link_A_11()
    {
        var plain = await H.NewUserAsync("Plain");
        var target = await H.NewUserAsync("Target");
        await using var them = H.As(plain);
        await using var db = ContextFor(them, plain);
        db.Set<Invite>().Add(new Invite
        {
            Id = Guid.CreateVersion7(), Kind = InviteKind.PasswordReset, TargetUserId = target, TokenHash = "x", GroupAssignments = "[]",
            ExpiresAt = H.Now.AddDays(1), CreatedAt = H.Now, CreatedBy = plain,
        });

        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
    }

    [Fact]
    public async Task A_circuit_with_no_sign_in_reads_no_users_settings_or_templates_A_11()
    {
        await using var them = H.As(Guid.CreateVersion7());
        await using var signedOut = ContextFor(them, Guid.Empty);
        await using var signedIn = ContextFor(them, H.UserId);

        foreach (var table in new[] { "Users", "ServerSettings", "UniverseTemplates" })
        {
            Assert.Equal(0, (await signedOut.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"{table}\"".ToFormattable()).ToListAsync()).Single());
            var visible = (await signedIn.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"{table}\"".ToFormattable()).ToListAsync()).Single();
            Assert.True(table == "ServerSettings" || visible > 0); // no settings are stored until an administrator changes one
        }
    }

    [Fact]
    public async Task A_plain_member_sees_the_whole_groups_member_count_A_11()
    {
        await using var asAdmin = await AdminAsync();
        var club = await asAdmin.Groups.CreateAsync("Club");
        var members = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            members.Add(await H.NewUserAsync($"Member {i}"));
            await asAdmin.Groups.AddMemberAsync(club.Id, members[i]);
        }

        await using var them = H.As(members[0]);
        Assert.Equal(3, Assert.Single(await them.Groups.ListAsync()).MemberCount);
    }

    [Fact]
    public async Task A_manager_sees_the_names_of_the_groups_a_universe_is_shared_with_W_03_3()
    {
        var u = await H.CreateClassicAsync();
        await using var asAdmin = await AdminAsync();
        var club = await asAdmin.Groups.CreateAsync("Writers' club");
        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, club.Id, UniverseRole.Viewer);

        var sharing = await H.Sharing().GetSharingAsync(u.Id); // the owner isn't in the group
        Assert.Contains(sharing.Grants, g => g.AudienceName == "Writers' club");
    }

    [Fact]
    public async Task The_explainer_names_only_the_groups_that_matter_to_the_universe_W_03_7()
    {
        var u = await H.CreateClassicAsync();
        await using var asAdmin = await AdminAsync();
        var shared = await asAdmin.Groups.CreateAsync("Shared group");
        var other = await asAdmin.Groups.CreateAsync("Private group");
        var person = await H.NewUserAsync("Person");
        await asAdmin.Groups.AddMemberAsync(shared.Id, person);
        await asAdmin.Groups.AddMemberAsync(other.Id, person);
        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, shared.Id, UniverseRole.Viewer);

        var explanation = await H.Sharing().ExplainAsync(u.Id, person);

        Assert.Contains(explanation.Lines, l => l.Contains("Shared group", StringComparison.Ordinal));
        Assert.DoesNotContain(explanation.Lines, l => l.Contains("Private group", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_app_role_cannot_read_the_migration_history_A_11()
    {
        await using var them = H.As(H.UserId);
        await using var db = ContextFor(them, H.UserId);

        var refused = await RefusedAsync(() => db.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"__EFMigrationsHistory\"").ToListAsync());

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Only_the_app_role_may_run_the_access_functions_A_11()
    {
        await using var connection = new NpgsqlConnection(H.AdminConnectionString);
        await connection.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE n.nspname = 'public' AND p.proname LIKE 'reunion\\_%' "
            + "AND has_function_privilege('public', p.oid, 'EXECUTE')", connection);
        Assert.Equal(0L, await cmd.ExecuteScalarAsync());
    }

    // ---- A.11: the startup check -----------------------------------------------------------------------------------------

    private sealed class PlainFactory(string connectionString) : IDbContextFactory<ReunionDbContext>
    {
        public ReunionDbContext CreateDbContext() =>
            new PostgresReunionDbContext(new DbContextOptionsBuilder<PostgresReunionDbContext>().UseNpgsql(connectionString).Options);
    }

    [Fact]
    public async Task The_startup_check_passes_for_the_production_setup_A_11()
    {
        await PostgresRowSecurity.VerifyEnforcedAsync(H.Get<IDbContextFactory<ReunionDbContext>>());
    }

    [Fact]
    public async Task The_startup_check_fails_when_the_app_connects_as_the_owner_without_switching_role_A_11()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PostgresRowSecurity.VerifyEnforcedAsync(new PlainFactory(H.AppConnectionString!)));
        Assert.Contains("owns the tables", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_startup_check_fails_for_a_table_without_row_level_security_A_11()
    {
        await using (var connection = new NpgsqlConnection(H.AdminConnectionString))
        {
            await connection.OpenAsync();
            await using var cmd = new NpgsqlCommand("CREATE TABLE \"Stray\" (\"Id\" integer)", connection);
            await cmd.ExecuteNonQueryAsync();
        }

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PostgresRowSecurity.VerifyEnforcedAsync(H.Get<IDbContextFactory<ReunionDbContext>>()));
        Assert.Contains("Stray", failure.Message, StringComparison.Ordinal);
    }

    // ---- Smaller findings ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Deleting_a_universe_tells_the_people_who_had_access_W_03_8()
    {
        var u = await H.CreateClassicAsync();
        var friend = await H.NewUserAsync("Friend");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, friend, UniverseRole.Viewer);
        await using var asAdmin = await AdminAsync();
        var told = new List<AccessChange>();
        var events = H.Get<AccessEvents>();
        void Listener(IReadOnlyList<AccessChange> changes) => told.AddRange(changes);
        events.Changed += Listener;
        try
        {
            await asAdmin.Universes.DeleteAsync(u.Id);
        }
        finally
        {
            events.Changed -= Listener;
        }

        Assert.Contains(told, c => c.UserId == friend && c.NewRole == UniverseRole.None);
        Assert.Contains(told, c => c.UserId == H.UserId && c.NewRole == UniverseRole.None);
    }

    [Fact]
    public void A_listener_that_throws_does_not_stop_the_others_W_03_8()
    {
        var events = new AccessEvents();
        var reached = false;
        events.Changed += _ => throw new InvalidOperationException("a closing circuit");
        events.Changed += _ => reached = true;

        events.Raise([new AccessChange(Guid.NewGuid(), Guid.NewGuid(), UniverseRole.Viewer, UniverseRole.None)]);

        Assert.True(reached);
    }

    [Fact]
    public void A_summary_that_forgets_its_role_has_no_access_not_ownership_W_03_10()
    {
        var summary = new UniverseSummary(Guid.NewGuid(), Guid.NewGuid(), "Saga", string.Empty, Guid.NewGuid(), DateTime.UnixEpoch);
        Assert.Equal(UniverseRole.None, summary.Role);
    }
}
