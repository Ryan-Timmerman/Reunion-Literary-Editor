using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;
using ReunionLiterary.Server.Accounts;

namespace ReunionLiterary.Server.Tests;

/// <summary>First-run setup, invites, password resets and account changes (W-01, W-02) on PostgreSQL.</summary>
public sealed class AccountTests(PostgresServer server) : IAsyncLifetime
{
    private const string GoodPassword = "correct horse battery";

    private AccountHarness? _harness;

    private AccountHarness H => _harness ?? throw new InvalidOperationException("Not initialized.");

    public async ValueTask InitializeAsync() => _harness = await AccountHarness.CreateAsync(server);

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private async Task<Guid> SetUpAdminAsync()
    {
        var result = await H.Accounts.SetupAsync(H.NewSetupToken(), "admin", GoodPassword, "The Admin");
        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        var admin = await H.Users.FindByNameAsync("admin");
        H.CurrentUser.Become(admin!.Id, isAdmin: true);
        return admin.Id;
    }

    [Fact]
    public async Task A_name_the_database_cannot_hold_is_refused_with_a_message_W_01_2()
    {
        foreach (var (userName, displayName) in new[] { ("ad\0min", "Admin"), ("admin", "Ad\0min"), ("admin", "Ad\ud83dmin") })
        {
            var result = await H.Accounts.SetupAsync(H.NewSetupToken(), userName, GoodPassword, displayName);
            Assert.False(result.Succeeded);
            Assert.Contains("can't be saved", Assert.Single(result.Errors), StringComparison.Ordinal);
        }

        Assert.True(await H.Accounts.NeedsSetupAsync());
    }

    [Fact]
    public async Task A_new_server_waits_for_setup_and_the_wrong_token_does_nothing_W_02_1()
    {
        Assert.True(await H.Accounts.NeedsSetupAsync());
        H.NewSetupToken();

        var result = await H.Accounts.SetupAsync("not the token", "admin", GoodPassword, "Admin");

        Assert.False(result.Succeeded);
        Assert.True(await H.Accounts.NeedsSetupAsync());
    }

    [Fact]
    public async Task Setup_makes_the_first_administrator_and_retires_the_token_W_02_1()
    {
        var token = H.NewSetupToken();

        var result = await H.Accounts.SetupAsync(token, "admin", GoodPassword, "The Admin");

        Assert.True(result.Succeeded);
        var account = await H.Users.FindByNameAsync("admin");
        Assert.True(account!.IsAdmin);
        Assert.True(await H.Users.CheckPasswordAsync(account, GoodPassword));
        Assert.False(H.Setup.IsActive);
        await using var db = H.OpenAdminDb();
        Assert.Equal("The Admin", (await db.Users.SingleAsync(u => u.Id == account.Id)).DisplayName); // the Users row has the same ID (A.2)
        Assert.False(await H.Accounts.NeedsSetupAsync());

        var again = await H.Accounts.SetupAsync(token, "second", GoodPassword, "Second");
        Assert.False(again.Succeeded);
    }

    [Fact]
    public async Task A_weak_password_is_refused_with_a_reason_and_leaves_no_account_W_01_1()
    {
        var token = H.NewSetupToken();
        var result = await H.Accounts.SetupAsync(token, "admin", "short", "Admin");

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Contains("10", StringComparison.Ordinal));
        Assert.True(await H.Accounts.NeedsSetupAsync());
        Assert.True(H.Setup.IsActive); // a typo doesn't burn the token
    }

    [Fact]
    public async Task An_invite_makes_an_account_in_the_invited_groups_and_only_once_W_02_4()
    {
        await SetUpAdminAsync();
        var family = await H.Groups.CreateAsync("Family");
        var made = await H.Invites.CreateInviteAsync([new GroupAssignment(family.Id, GroupRole.Member)]);
        H.CurrentUser.Become(Guid.Empty, isAdmin: false); // the visitor following the link

        Assert.NotNull(await H.Accounts.PeekAsync(made.Token));
        var result = await H.Accounts.RedeemInviteAsync(made.Token, "alice", GoodPassword, "Alice");

        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        var alice = await H.Users.FindByNameAsync("alice");
        Assert.False(alice!.IsAdmin);
        await using (var db = H.OpenAdminDb())
        {
            Assert.Equal(family.Id, (await db.Set<GroupMembership>().SingleAsync(m => m.UserId == alice.Id && m.ValidTo == null)).GroupId);
            Assert.Equal(alice.Id, (await db.Set<Invite>().SingleAsync()).UsedBy);
        }

        Assert.Null(await H.Accounts.PeekAsync(made.Token));
        Assert.False((await H.Accounts.RedeemInviteAsync(made.Token, "mallory", GoodPassword, "Mallory")).Succeeded);
        Assert.Null(await H.Users.FindByNameAsync("mallory"));
    }

    [Fact]
    public async Task A_failed_sign_up_gives_the_invite_back_W_02_4()
    {
        await SetUpAdminAsync();
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        Assert.False((await H.Accounts.RedeemInviteAsync(made.Token, "alice", "short", "Alice")).Succeeded);
        Assert.False((await H.Accounts.RedeemInviteAsync(made.Token, "admin", GoodPassword, "Taken")).Succeeded); // the name is taken

        Assert.True((await H.Accounts.RedeemInviteAsync(made.Token, "alice", GoodPassword, "Alice")).Succeeded);
    }

    [Fact]
    public async Task Two_people_using_one_invite_get_one_account_W_02_4()
    {
        await SetUpAdminAsync();
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        var results = await Task.WhenAll(
            Task.Run(() => H.Accounts.RedeemInviteAsync(made.Token, "first", GoodPassword, "First")),
            Task.Run(() => H.Accounts.RedeemInviteAsync(made.Token, "second", GoodPassword, "Second")));

        Assert.Single(results, r => r.Succeeded);
    }

    [Fact]
    public async Task A_reset_link_sets_a_new_password_once_and_ends_old_sign_ins_W_02_5()
    {
        var adminId = await SetUpAdminAsync();
        var aliceInvite = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);
        await H.Accounts.RedeemInviteAsync(aliceInvite.Token, "alice", GoodPassword, "Alice");
        var alice = (await H.Users.FindByNameAsync("alice"))!;
        var stamp = alice.SecurityStamp;
        H.CurrentUser.Become(adminId, isAdmin: true);
        var reset = await H.Invites.CreatePasswordResetAsync(alice.Id);
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        var result = await H.Accounts.RedeemResetAsync(reset.Token, "a brand new password");

        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        alice = (await H.Users.FindByNameAsync("alice"))!;
        Assert.True(await H.Users.CheckPasswordAsync(alice, "a brand new password"));
        Assert.False(await H.Users.CheckPasswordAsync(alice, GoodPassword));
        Assert.NotEqual(stamp, alice.SecurityStamp);
        Assert.False((await H.Accounts.RedeemResetAsync(reset.Token, "yet another password")).Succeeded);
    }

    [Fact]
    public async Task An_invite_link_cannot_be_used_as_a_reset_link_W_02_5()
    {
        await SetUpAdminAsync();
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        Assert.False((await H.Accounts.RedeemResetAsync(made.Token, GoodPassword)).Succeeded);
        Assert.NotNull(await H.Accounts.PeekAsync(made.Token)); // and the invite is still good
    }

    [Fact]
    public async Task A_disabled_account_is_blocked_and_its_sessions_end_W_02_6()
    {
        var adminId = await SetUpAdminAsync();
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);
        await H.Accounts.RedeemInviteAsync(made.Token, "alice", GoodPassword, "Alice");
        var alice = (await H.Users.FindByNameAsync("alice"))!;
        var stamp = alice.SecurityStamp;
        H.CurrentUser.Become(adminId, isAdmin: true);

        Assert.True((await H.Accounts.SetDisabledAsync(alice.Id, true)).Succeeded);

        alice = (await H.Users.FindByNameAsync("alice"))!;
        Assert.True(await H.Users.IsLockedOutAsync(alice));
        Assert.NotEqual(stamp, alice.SecurityStamp);
        Assert.True((await H.Accounts.ListAsync()).Single(a => a.Id == alice.Id).IsDisabled);

        Assert.True((await H.Accounts.SetDisabledAsync(alice.Id, false)).Succeeded);
        Assert.False(await H.Users.IsLockedOutAsync((await H.Users.FindByNameAsync("alice"))!));
        Assert.False((await H.Accounts.SetDisabledAsync(adminId, true)).Succeeded); // not your own
    }

    [Fact]
    public async Task Only_administrators_manage_accounts_W_02_1()
    {
        await SetUpAdminAsync();
        await H.SignInAsAsync("Member", isAdmin: false);

        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Accounts.ListAsync());
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Accounts.SetAdminAsync(Guid.NewGuid(), true));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Accounts.RemoveAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task The_last_administrator_cannot_be_demoted_or_removed_W_02_1()
    {
        var adminId = await SetUpAdminAsync();

        Assert.False((await H.Accounts.SetAdminAsync(adminId, false)).Succeeded);
        Assert.False((await H.Accounts.RemoveAsync(adminId)).Succeeded);
    }

    [Fact]
    public async Task An_account_that_owns_a_universe_cannot_be_removed_until_it_is_transferred_W_02_6()
    {
        var adminId = await SetUpAdminAsync();
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);
        await H.Accounts.RedeemInviteAsync(made.Token, "alice", GoodPassword, "Alice");
        var alice = (await H.Users.FindByNameAsync("alice"))!;
        H.CurrentUser.Become(alice.Id, isAdmin: false);
        var universe = await H.Get<UniverseService>().CreateFromTemplateAsync(BuiltInTemplates.TrwEdit3ClassicId, "Alice's saga");
        H.CurrentUser.Become(adminId, isAdmin: true);

        var refused = await H.Accounts.RemoveAsync(alice.Id);
        Assert.False(refused.Succeeded);
        Assert.NotNull(await H.Users.FindByNameAsync("alice"));

        await H.Get<SharingService>().TransferOwnershipAsync(universe.Id, adminId, keepManagerAccess: false);
        Assert.True((await H.Accounts.RemoveAsync(alice.Id)).Succeeded);
        Assert.Null(await H.Users.FindByNameAsync("alice"));
        await using var db = H.OpenAdminDb();
        Assert.True(await db.Users.AnyAsync(u => u.Id == alice.Id)); // the Users row stays, so attribution still has a name
    }

    // ---- Phase 6 review fixes --------------------------------------------------------------------------------------------

    private async Task<Guid> MakeAccountAsync(string userName, bool isAdmin = false)
    {
        var previous = (H.CurrentUser.UserId, H.CurrentUser.IsServerAdmin);
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);
        var result = await H.Accounts.RedeemInviteAsync(made.Token, userName, GoodPassword, userName);
        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        var account = (await H.Users.FindByNameAsync(userName))!;
        H.CurrentUser.Become(previous.UserId, previous.IsServerAdmin);
        if (isAdmin)
        {
            Assert.True((await H.Accounts.SetAdminAsync(account.Id, true)).Succeeded);
        }

        return account.Id;
    }

    private async Task<bool> IsDisabledAsync(Guid id)
    {
        var account = (await H.Users.FindByIdAsync(id.ToString("D")))!;
        return AccountService.IsDisabled(account, H.Clock.GetUtcNow());
    }

    [Fact]
    public async Task A_reset_link_made_before_the_account_was_disabled_no_longer_works_W_02_5()
    {
        await SetUpAdminAsync();
        var alice = await MakeAccountAsync("alice");
        var reset = await H.Invites.CreatePasswordResetAsync(alice);
        Assert.True((await H.Accounts.SetDisabledAsync(alice, true)).Succeeded);
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        var result = await H.Accounts.RedeemResetAsync(reset.Token, "a brand new password");

        Assert.False(result.Succeeded);
        Assert.True(await IsDisabledAsync(alice));
        Assert.False(await H.Users.CheckPasswordAsync((await H.Users.FindByNameAsync("alice"))!, "a brand new password"));
    }

    [Fact]
    public async Task A_reset_link_made_for_a_disabled_account_does_not_enable_it_W_02_6()
    {
        await SetUpAdminAsync();
        var alice = await MakeAccountAsync("alice");
        Assert.True((await H.Accounts.SetDisabledAsync(alice, true)).Succeeded);
        var reset = await H.Invites.CreatePasswordResetAsync(alice);
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        Assert.False((await H.Accounts.RedeemResetAsync(reset.Token, "a brand new password")).Succeeded);

        Assert.True(await IsDisabledAsync(alice));
    }

    [Fact]
    public async Task A_used_reset_link_stays_used_even_if_released_W_02_5()
    {
        var adminId = await SetUpAdminAsync();
        var alice = await MakeAccountAsync("alice");
        var reset = await H.Invites.CreatePasswordResetAsync(alice);
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);
        Assert.True((await H.Accounts.RedeemResetAsync(reset.Token, "a brand new password")).Succeeded);

        await H.Invites.ReleaseAsync(reset.Invite.Id);

        Assert.False((await H.Accounts.RedeemResetAsync(reset.Token, "yet another password")).Succeeded);
        Assert.NotEqual(Guid.Empty, adminId);
    }

    [Fact]
    public async Task The_last_administrator_who_can_sign_in_is_protected_W_02_1()
    {
        var first = await SetUpAdminAsync();
        var second = await MakeAccountAsync("second", isAdmin: true);
        Assert.True((await H.Accounts.SetDisabledAsync(second, true)).Succeeded); // one disabled administrator doesn't count

        Assert.False((await H.Accounts.SetAdminAsync(first, false)).Succeeded);
        Assert.False((await H.Accounts.RemoveAsync(first)).Succeeded);

        Assert.True((await H.Accounts.SetDisabledAsync(second, false)).Succeeded);
        Assert.True((await H.Accounts.SetAdminAsync(first, false)).Succeeded);
        Assert.False((await H.Accounts.SetDisabledAsync(second, true)).Succeeded); // now the only one
    }

    [Fact]
    public async Task Two_administrators_demoting_each_other_at_once_leave_one_W_02_1()
    {
        var first = await SetUpAdminAsync();
        var second = await MakeAccountAsync("second", isAdmin: true);
        await using var scopeA = H.NewScope();
        await using var scopeB = H.NewScope();
        var a = scopeA.ServiceProvider.GetRequiredService<AccountService>();
        var b = scopeB.ServiceProvider.GetRequiredService<AccountService>();

        var results = await Task.WhenAll(Task.Run(() => a.SetAdminAsync(first, false)), Task.Run(() => b.SetAdminAsync(second, false)));

        Assert.Equal(1, results.Count(r => r.Succeeded));
        Assert.Equal(1, await H.Users.Users.CountAsync(u => u.IsAdmin));
    }

    [Fact]
    public async Task An_invite_made_by_an_administrator_who_was_then_disabled_does_not_work_W_02_4()
    {
        await SetUpAdminAsync();
        var second = await MakeAccountAsync("second", isAdmin: true);
        H.CurrentUser.Become(second, isAdmin: true);
        var made = await H.Invites.CreateInviteAsync();
        var firstAccount = (await H.Users.FindByNameAsync("admin"))!;
        H.CurrentUser.Become(firstAccount.Id, isAdmin: true);
        Assert.True((await H.Accounts.SetDisabledAsync(second, true)).Succeeded);
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);

        Assert.False((await H.Accounts.RedeemInviteAsync(made.Token, "mallory", GoodPassword, "Mallory")).Succeeded);

        Assert.Null(await H.Users.FindByNameAsync("mallory"));
    }

    [Fact]
    public async Task The_app_role_cannot_read_the_sign_in_tables_A_11()
    {
        await using var db = H.OpenAdminDb();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("SET ROLE reunion_app");

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync("SELECT count(*) FROM \"AspNetUsers\""));

        var postgres = Assert.IsType<Npgsql.PostgresException>(ex as Npgsql.PostgresException ?? ex.InnerException);
        Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, postgres.SqlState);
    }
}
