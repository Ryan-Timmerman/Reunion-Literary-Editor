using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Global visibility (W-03.5): a universe anyone can read without signing in, through the built-in guest account. PostgreSQL only,
/// run as the production role so row-level security applies (A.11).
/// </summary>
public sealed class GlobalVisibilityTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    private async Task AllowGlobalAsync(bool allow = true)
    {
        H.User.IsServerAdmin = true;
        await H.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowGlobalSharing, allow);
        H.User.IsServerAdmin = false;
    }

    private async Task<UserScope> GuestAsync()
    {
        await H.Get<GuestAccessService>().EnsureAsync();
        return H.As(GuestAccount.UserId);
    }

    [Fact]
    public async Task A_global_universe_is_readable_by_the_guest_and_a_private_one_is_not_W_03_5()
    {
        await AllowGlobalAsync();
        var open = await H.CreateClassicAsync("Open");
        var closed = await H.CreateClassicAsync("Closed");
        await H.Sharing().SetGrantAsync(open.Id, GrantAudienceType.Global, null, UniverseRole.Viewer);

        await using var guest = await GuestAsync();
        Assert.Equal(["Open"], (await guest.Universes.ListAsync()).Select(u => u.Name));
        Assert.Equal(UniverseRole.Viewer, (await guest.Universes.GetAsync(open.Id)).Role);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => guest.Universes.GetAsync(closed.Id));
    }

    [Fact]
    public async Task A_universe_made_global_before_the_guest_exists_reaches_it_at_startup_W_03_5()
    {
        await AllowGlobalAsync();
        var open = await H.CreateClassicAsync("Open");
        await H.Sharing().SetGrantAsync(open.Id, GrantAudienceType.Global, null, UniverseRole.Viewer);

        await using var guest = await GuestAsync(); // the guest's row is made now, and takes the universe's access with it
        Assert.Equal(UniverseRole.Viewer, (await guest.Universes.GetAsync(open.Id)).Role);
    }

    [Fact]
    public async Task The_guest_cannot_write_create_or_share_W_03_5()
    {
        await AllowGlobalAsync();
        var open = await H.CreateClassicAsync("Open");
        await H.Sharing().SetGrantAsync(open.Id, GrantAudienceType.Global, null, UniverseRole.Viewer);

        await using var guest = await GuestAsync();
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => guest.Nodes.CreateAsync(open.Root, open.Types["series"]));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => guest.Universes.CreateFromTemplateAsync(ReunionLiterary.Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Mine"));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => guest.Sharing.SetGrantAsync(open.Id, GrantAudienceType.Global, null, UniverseRole.Viewer));
        await Assert.ThrowsAnyAsync<Exception>(() => guest.Invites.CreateInviteAsync(lifetime: TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task The_guest_gets_Global_but_never_Everyones_grant_W_03_5()
    {
        await AllowGlobalAsync();
        var shared = await H.CreateClassicAsync("Shared with accounts");
        await using var guest = await GuestAsync();
        var account = await H.NewUserAsync("Account"); // before the grant: the recompute for a new account is AccountService's job
        await H.Sharing().SetGrantAsync(shared.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);

        await using var them = H.As(account);
        Assert.Equal(UniverseRole.Viewer, (await them.Universes.GetAsync(shared.Id)).Role); // an account reads what Everyone gets
        Assert.Empty(await guest.Universes.ListAsync()); // the guest does not
    }

    [Fact]
    public async Task Accounts_read_global_universes_too_and_the_rule_agrees_with_the_SQL_A_11()
    {
        await AllowGlobalAsync();
        var open = await H.CreateClassicAsync("Open");
        await H.Sharing().SetGrantAsync(open.Id, GrantAudienceType.Global, null, UniverseRole.Viewer);
        await H.Get<GuestAccessService>().EnsureAsync();
        var account = await H.NewUserAsync("Account");
        await H.Sharing().SetGrantAsync(open.Id, GrantAudienceType.User, account, UniverseRole.Editor);

        await using var db = H.OpenAdminDb();
        var grants = (await db.Set<UniverseGrant>().AsNoTracking().Current().Where(g => g.UniverseId == open.Id).ToListAsync())
            .Select(g => new GrantEntry(g.AudienceType, g.AudienceId, g.Role)).ToList();
        var rows = await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UniverseId == open.Id).ToDictionaryAsync(r => r.UserId, r => r.Role);
        foreach (var user in await db.Users.AsNoTracking().Select(x => x.Id).ToListAsync())
        {
            Assert.Equal(AccessRules.Effective(H.UserId, user, grants, new HashSet<Guid>()).Role, rows.GetValueOrDefault(user, UniverseRole.None));
        }

        Assert.Equal(UniverseRole.Editor, rows[account]); // their own grant still beats Global's Viewer
        Assert.Equal(UniverseRole.Viewer, rows[GuestAccount.UserId]);
    }

    [Fact]
    public async Task A_global_grant_needs_the_server_setting_and_only_Viewer_W_03_5()
    {
        var u = await H.CreateClassicAsync();
        var refused = await Assert.ThrowsAsync<DataException>(() => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Global, null, UniverseRole.Viewer));
        Assert.Contains("global", refused.Message, StringComparison.OrdinalIgnoreCase);

        await AllowGlobalAsync();
        await Assert.ThrowsAsync<DataException>(() => H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Global, null, UniverseRole.Editor));
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.Global, null, UniverseRole.Viewer);
    }

    [Fact]
    public async Task The_guest_sees_only_the_names_it_needs_and_saves_no_preferences_W_03_5()
    {
        await AllowGlobalAsync();
        var open = await H.CreateClassicAsync("Open");
        await H.Sharing().SetGrantAsync(open.Id, GrantAudienceType.Global, null, UniverseRole.Viewer);
        var stranger = await H.NewUserAsync("Somebody Else");

        await using var guest = await GuestAsync();
        await using var db = await guest.Get<IDbContextFactory<ReunionDbContext>>().CreateDbContextAsync();
        db.SetSessionUser(GuestAccount.UserId, isAdmin: false);
        var visible = await db.Users.AsNoTracking().Select(u => u.Id).ToListAsync();
        Assert.Contains(H.UserId, visible); // the owner of a global universe, to name them
        Assert.DoesNotContain(stranger, visible);

        await guest.Get<PreferenceService>().SetAsync("theme", "dark"); // quietly nothing
        await using var admin = H.OpenAdminDb();
        Assert.False(await admin.UserPreferences.AnyAsync(p => p.UserId == GuestAccount.UserId));
    }
}
