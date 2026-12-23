using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Server.Tests;

/// <summary>What disabling and removing an account do to its structure designs (W-14.12), in the production setup (A.11).</summary>
public sealed class AccountDesignTests(PostgresServer server) : IAsyncLifetime
{
    private AccountHarness? _harness;
    private Guid _admin;

    private AccountHarness H => _harness ?? throw new InvalidOperationException("Not initialized.");
    private StructureDesignService Designs => H.Get<StructureDesignService>();

    public async ValueTask InitializeAsync()
    {
        _harness = await AccountHarness.CreateAsync(server.AsAppRole);
        var result = await H.Accounts.SetupAsync(H.NewSetupToken(), "admin", "correct horse battery", "The Admin");
        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        _admin = (await H.Users.FindByNameAsync("admin"))!.Id;
        AsAdmin();
    }

    public async ValueTask DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private void AsAdmin() => H.CurrentUser.Become(_admin, isAdmin: true);

    private async Task<Guid> AccountAsync(string name)
    {
        AsAdmin();
        var made = await H.Invites.CreateInviteAsync();
        H.CurrentUser.Become(Guid.Empty, isAdmin: false);
        var result = await H.Accounts.RedeemInviteAsync(made.Token, name, "correct horse battery", name);
        Assert.True(result.Succeeded, string.Join(" ", result.Errors));
        AsAdmin();
        return (await H.Users.FindByNameAsync(name))!.Id;
    }

    private static StructureBlueprint Blueprint(string name) => new()
    {
        Name = name,
        Views = [new() { Key = "books", Name = "Books" }],
        ItemTypes = [new() { Key = "case", Name = "Case", Plural = "Cases", View = "books" }],
    };

    private async Task<(Guid Id, string Code)> SharedAsync(string name)
    {
        var design = (await Designs.SaveAsync(Blueprint(name))).Design!.Info;
        return (design.Id, (await Designs.CreateShareCodeAsync(design.Id, design.Version)).Code);
    }

    private async Task<List<StructureDesign>> RowsAsync(Guid userId)
    {
        await using var db = H.OpenAdminDb();
        return await db.Set<StructureDesign>().AsNoTracking().Where(d => d.UserId == userId).ToListAsync();
    }

    [Fact]
    public async Task Disabling_an_account_ends_its_share_codes_and_keeps_its_designs_W_14_12()
    {
        var alice = await AccountAsync("alice");
        var bob = await AccountAsync("bob");
        H.CurrentUser.Become(alice, isAdmin: false);
        var mine = await SharedAsync("Alice's");
        H.CurrentUser.Become(bob, isAdmin: false);
        var theirs = await SharedAsync("Bob's");
        AsAdmin();

        Assert.True((await H.Accounts.SetDisabledAsync(alice, true)).Succeeded);

        Assert.Null(Assert.Single(await RowsAsync(alice)).ShareHash);
        Assert.NotNull(Assert.Single(await RowsAsync(bob)).ShareHash);
        H.CurrentUser.Become(bob, isAdmin: false);
        await Assert.ThrowsAsync<DataException>(() => Designs.RedeemShareCodeAsync(mine.Code));
        await Designs.RedeemShareCodeAsync(theirs.Code);

        // Enabling it again doesn't bring the code back.
        AsAdmin();
        Assert.True((await H.Accounts.SetDisabledAsync(alice, false)).Succeeded);
        await Assert.ThrowsAsync<DataException>(() => Designs.RedeemShareCodeAsync(mine.Code));
    }

    [Fact]
    public async Task Removing_an_account_deletes_its_designs_and_nothing_else_W_14_12()
    {
        var alice = await AccountAsync("alice");
        var bob = await AccountAsync("bob");
        H.CurrentUser.Become(bob, isAdmin: false);
        await SharedAsync("Bob's");
        var copied = await SharedAsync("Copied");
        H.CurrentUser.Become(alice, isAdmin: false);
        var copy = await Designs.RedeemShareCodeAsync(copied.Code);
        var used = (await Designs.SaveAsync(Blueprint("Used"))).Design!.Info;
        await SharedAsync("Unused");
        var universe = await H.Get<UniverseService>().CreateFromDesignAsync(used.Id, used.Version, "Alice's world");
        // A universe's owner can't be removed, so it goes to Bob first.
        AsAdmin();
        await H.Get<SharingService>().TransferOwnershipAsync(universe.Id, bob);
        Assert.Equal(3, (await RowsAsync(alice)).Count);

        var removed = await H.Accounts.RemoveAsync(alice);

        Assert.True(removed.Succeeded, string.Join(" ", removed.Errors));
        Assert.Empty(await RowsAsync(alice));
        Assert.Equal(2, (await RowsAsync(bob)).Count);
        await using (var db = H.OpenAdminDb())
        {
            Assert.True(await db.Universes.AnyAsync(u => u.Id == universe.Id));
        }

        // Their session, not ended yet, can't leave a new one behind.
        H.CurrentUser.Become(alice, isAdmin: false);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => Designs.SaveAsync(Blueprint("Late")));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => Designs.RedeemShareCodeAsync(copied.Code));
        Assert.Equal(DataErrorCode.NotFound, (await Assert.ThrowsAsync<DataException>(() => Designs.SaveAsync(Blueprint("Late"), copy.Info.Id, 1))).Code);
        Assert.Empty(await RowsAsync(alice));
    }

    [Fact]
    public async Task A_save_under_way_while_the_account_is_removed_leaves_nothing_behind_W_14_12()
    {
        var alice = await AccountAsync("alice");
        H.CurrentUser.Become(alice, isAdmin: false);
        await Designs.SaveAsync(Blueprint("First"));

        // Holding the designs lock as a save does: the removal must wait for it, then take that save's row too.
        await using var holder = H.OpenAdminDb();
        await using var tx = await holder.Database.BeginTransactionAsync();
        var name = "reunion:designs:" + alice.ToString("N");
        await holder.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))");
        AsAdmin();
        await using var scope = H.NewScope();
        var removal = scope.ServiceProvider.GetRequiredService<AdminService>().RetireUserAsync(alice);
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.False(removal.IsCompleted);
        var late = new StructureDesign
        {
            Id = Guid.CreateVersion7(), UserId = alice, Name = "Late", Description = "", Definition = "{}", Version = 1,
            CreatedAt = H.Clock.GetUtcNow().UtcDateTime, UpdatedAt = H.Clock.GetUtcNow().UtcDateTime,
        };
        holder.Add(late);
        await holder.SaveChangesAsync();
        await tx.CommitAsync();
        await removal;

        Assert.Empty(await RowsAsync(alice));
    }

    [Fact]
    public async Task The_functions_that_touch_others_designs_are_for_administrators_and_removed_accounts_W_14_12()
    {
        var alice = await AccountAsync("alice");
        var bob = await AccountAsync("bob");
        H.CurrentUser.Become(alice, isAdmin: false);
        await SharedAsync("Alice's");

        // A member can't call either, and an administrator can't delete the designs of an account that isn't removed.
        foreach (var (caller, admin, function) in new[]
        {
            (bob, false, "reunion_end_design_shares"), (bob, false, "reunion_delete_removed_designs"),
            (_admin, true, "reunion_delete_removed_designs"),
        })
        {
            var refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => CallAsync(caller, admin, function, alice));
            Assert.Equal("42501", refused.SqlState);
        }

        Assert.NotNull(Assert.Single(await RowsAsync(alice)).ShareHash);
    }

    // Calls a function as the app does: as reunion_app, with the caller's session settings.
    private async Task CallAsync(Guid caller, bool admin, string function, Guid target)
    {
        H.CurrentUser.Become(caller, admin);
        await using var db = await H.Get<IDbContextFactory<ReunionDbContext>>().CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlRawAsync(
            "SELECT set_config('app.user_id', {0}, true), set_config('app.is_admin', {1}, true)", caller.ToString("D"), admin ? "true" : "false");
        var call = function == "reunion_end_design_shares"
            ? (FormattableString)$"SELECT reunion_end_design_shares({target})"
            : $"SELECT reunion_delete_removed_designs({target})";
        await db.Database.ExecuteSqlAsync(call);
        await tx.CommitAsync();
    }
}
