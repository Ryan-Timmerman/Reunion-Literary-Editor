using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Postgres;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Structure designs (W-14.12). PostgreSQL only, run as the production role so row-level security applies (A.11).</summary>
public sealed class StructureDesignTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    private Guid _adminId;

    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    private StructureDesignService Designs => H.Get<StructureDesignService>();

    private static StructureBlueprint Blueprint(string name = "Harbor Street Mysteries") => new()
    {
        Name = name,
        Description = "A detective series",
        Views = [new() { Key = "books", Name = "Books" }],
        ItemTypes = [new() { Key = "case", Name = "Case", Plural = "Cases", View = "books" }],
    };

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

    private async Task<Guid> TokenAsync(UniverseRole cap = UniverseRole.Editor) =>
        (await H.Get<AgentService>().CreateTokenAsync("Laptop assistant", cap, TimeSpan.FromDays(30))).Info.Id;

    private async Task<StructureDesignDetail> SaveDesignAsync(string name = "Harbor Street Mysteries") =>
        (await Designs.SaveAsync(Blueprint(name))).Design!;

    private static async Task FailsAsync(DataErrorCode code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<DataException>(action)).Code);

    private static async Task DeniedAsync(Func<Task> action) => await Assert.ThrowsAsync<UniverseAccessDeniedException>(action);

    private async Task<int> UniverseCountAsync()
    {
        await using var db = H.OpenAdminDb();
        return await db.Universes.CountAsync();
    }

    [Fact]
    public async Task A_design_can_be_saved_replaced_listed_and_deleted_W_14_12()
    {
        var first = await Designs.SaveAsync(Blueprint());
        Assert.Empty(first.Issues);
        var design = first.Design!;
        Assert.Equal((1, "A detective series", (Guid?)null, (string?)null), (design.Info.Version, design.Info.Description, design.Info.AgentTokenId, design.Info.AgentName));
        Assert.Contains(design.Structure.NodeTypes, t => t.Key == "case");

        H.Tick();
        var second = (await Designs.SaveAsync(Blueprint("Renamed"), design.Info.Id, 1)).Design!;
        Assert.Equal((2, "Renamed", design.Info.CreatedAt), (second.Info.Version, second.Info.Name, second.Info.CreatedAt));
        Assert.True(second.Info.UpdatedAt > design.Info.UpdatedAt);
        Assert.Equal("Renamed", Assert.Single(await Designs.ListAsync()).Name);
        Assert.Equal(2, (await Designs.GetAsync(design.Info.Id)).Info.Version);

        await FailsAsync(DataErrorCode.Conflict, () => Designs.SaveAsync(Blueprint(), design.Info.Id, 1));
        await FailsAsync(DataErrorCode.Invalid, () => Designs.SaveAsync(Blueprint(), design.Info.Id));
        await FailsAsync(DataErrorCode.NotFound, () => Designs.SaveAsync(Blueprint(), Guid.CreateVersion7(), 1));

        await Designs.DeleteAsync(design.Info.Id);
        Assert.Empty(await Designs.ListAsync());
        await FailsAsync(DataErrorCode.NotFound, () => Designs.GetAsync(design.Info.Id));
        await FailsAsync(DataErrorCode.NotFound, () => Designs.DeleteAsync(design.Info.Id));
    }

    [Fact]
    public async Task An_invalid_blueprint_reports_every_problem_and_stores_nothing_W_14_12()
    {
        var result = await Designs.SaveAsync(Blueprint() with { Name = "", Views = [new() { Key = "Bad", Name = "" }] });

        Assert.Null(result.Design);
        Assert.True(result.Issues.Count(i => i.Severity == IssueSeverity.Error) >= 3);
        Assert.Empty(await Designs.ListAsync());
    }

    [Fact]
    public async Task Another_user_and_an_administrator_cannot_reach_a_design_W_14_12_A_11()
    {
        var design = await SaveDesignAsync();
        var id = design.Info.Id;
        var strangerId = await H.NewUserAsync("Stranger");
        var admin = await AdminAsync();
        await using var stranger = H.As(strangerId);
        await using var adminScope = admin;

        foreach (var other in new[] { stranger, admin })
        {
            var designs = other.Get<StructureDesignService>();
            Assert.Empty(await designs.ListAsync());
            await FailsAsync(DataErrorCode.NotFound, () => designs.GetAsync(id));
            await FailsAsync(DataErrorCode.NotFound, () => designs.SaveAsync(Blueprint("Taken"), id, 1));
            await FailsAsync(DataErrorCode.NotFound, () => designs.DeleteAsync(id));
            await FailsAsync(DataErrorCode.NotFound, () => other.Universes.CreateFromDesignAsync(id, 1, "Mine now"));
        }

        Assert.Equal("Harbor Street Mysteries", (await Designs.GetAsync(id)).Info.Name);
        Assert.Equal(0, await UniverseCountAsync());
    }

    [Theory]
    [InlineData("stranger", false)]
    [InlineData("stranger", true)]
    [InlineData("nobody", false)]
    [InlineData("guest", false)]
    public async Task Raw_SQL_cannot_reach_someone_elses_design_W_14_12_A_11(string who, bool isAdmin)
    {
        await SaveDesignAsync();
        Guid? userId = who switch
        {
            "stranger" => await H.NewUserAsync("Stranger"),
            "guest" => GuestAccount.UserId,
            _ => null,
        };
        await using var db = await H.OpenDbAsync();
        db.SetSessionUser(userId, isAdmin);

        Assert.Empty(await db.Set<StructureDesign>().ToListAsync());
        Assert.Equal(0, await db.Database.ExecuteSqlRawAsync("UPDATE \"StructureDesigns\" SET \"Name\" = 'taken'"));
        Assert.Equal(0, await db.Database.ExecuteSqlRawAsync("DELETE FROM \"StructureDesigns\""));
        db.Set<StructureDesign>().Add(Row(H.UserId));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_policies_let_the_owner_in_and_keep_the_guest_out_even_of_its_own_rows_W_14_12_A_11()
    {
        await using (var db = await H.OpenDbAsync())
        {
            db.SetSessionUser(H.UserId, false);
            db.Set<StructureDesign>().Add(Row(H.UserId));
            await db.SaveChangesAsync();
            Assert.Single(await db.Set<StructureDesign>().ToListAsync());
        }

        await H.Users.EnsureAsync(GuestAccount.UserId, "Guest");
        await using (var db = await H.OpenDbAsync())
        {
            db.SetSessionUser(GuestAccount.UserId, false);
            db.Set<StructureDesign>().Add(Row(GuestAccount.UserId));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await using var guest = H.As(GuestAccount.UserId);
        await DeniedAsync(() => guest.Get<StructureDesignService>().ListAsync());
        await DeniedAsync(() => guest.Get<StructureDesignService>().SaveAsync(Blueprint()));
        await DeniedAsync(() => guest.Universes.CreateFromDesignAsync(Guid.CreateVersion7(), 1, "x"));
        await PostgresRowSecurity.VerifyEnforcedAsync(H.Get<IDbContextFactory<ReunionDbContext>>());
    }

    private StructureDesign Row(Guid userId) => new()
    {
        Id = Guid.CreateVersion7(), UserId = userId, Name = "n", Description = "", Definition = "{}", DefinitionVersion = 1, Version = 1,
        CreatedAt = H.Now, UpdatedAt = H.Now,
    };

    [Fact]
    public async Task An_agent_saves_and_reads_but_cannot_delete_or_create_W_14_12()
    {
        await AllowAgentsAsync();
        var tokenId = await TokenAsync();
        await using var agent = H.AsAgent(H.UserId, tokenId);
        var designs = agent.Get<StructureDesignService>();

        var saved = (await designs.SaveAsync(Blueprint())).Design!;

        Assert.Equal((tokenId, "Laptop assistant"), (saved.Info.AgentTokenId!.Value, saved.Info.AgentName));
        Assert.Equal("Laptop assistant", Assert.Single(await Designs.ListAsync()).AgentName);
        await DeniedAsync(() => designs.DeleteAsync(saved.Info.Id));
        await DeniedAsync(() => agent.Universes.CreateFromDesignAsync(saved.Info.Id, 1, "Mine"));
        await DeniedAsync(() => agent.Universes.CreateAsync("Mine", BuiltInTemplates.Blank.Structure));
        await DeniedAsync(() => agent.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Mine"));
        Assert.Equal(0, await UniverseCountAsync());
    }

    [Fact]
    public async Task With_the_switch_off_agents_are_refused_everything_and_people_are_not_W_14_12()
    {
        await AllowAgentsAsync();
        var tokenId = await TokenAsync();
        var design = await SaveDesignAsync();
        await AllowAgentsAsync(false);
        await using var agent = H.AsAgent(H.UserId, tokenId);

        await AssertAgentShutOutAsync(agent.Get<StructureDesignService>(), design.Info.Id);

        Assert.Single(await Designs.ListAsync());
        await Designs.SaveAsync(Blueprint("Still mine"), design.Info.Id, 1);
        await H.Universes.CreateFromDesignAsync(design.Info.Id, 2, "Still mine");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_revoked_or_expired_token_is_refused_W_14_12(bool revoke)
    {
        await AllowAgentsAsync();
        var tokenId = await TokenAsync();
        var design = await SaveDesignAsync();
        if (revoke)
        {
            await H.Get<AgentService>().RevokeTokenAsync(tokenId);
        }
        else
        {
            H.Tick(TimeSpan.FromDays(31));
        }

        await using var agent = H.AsAgent(H.UserId, tokenId);
        await AssertAgentShutOutAsync(agent.Get<StructureDesignService>(), design.Info.Id);
    }

    private static async Task AssertAgentShutOutAsync(StructureDesignService designs, Guid id)
    {
        await DeniedAsync(() => designs.ListAsync());
        await DeniedAsync(() => designs.GetAsync(id));
        await DeniedAsync(() => designs.SaveAsync(Blueprint()));
        await DeniedAsync(() => designs.SaveAsync(Blueprint(), id, 1));
        await DeniedAsync(() => designs.DeleteAsync(id));
    }

    [Fact]
    public async Task A_read_only_token_reads_designs_but_cannot_save_W_14_12()
    {
        await AllowAgentsAsync();
        var design = await SaveDesignAsync();
        await using var agent = H.AsAgent(H.UserId, await TokenAsync(UniverseRole.Viewer));
        var designs = agent.Get<StructureDesignService>();

        Assert.Single(await designs.ListAsync());
        Assert.Equal(design.Info.Id, (await designs.GetAsync(design.Info.Id)).Info.Id);
        await DeniedAsync(() => designs.SaveAsync(Blueprint()));
        await DeniedAsync(() => designs.SaveAsync(Blueprint(), design.Info.Id, 1));
        await DeniedAsync(() => designs.DeleteAsync(design.Info.Id));
        Assert.Equal(1, Assert.Single(await Designs.ListAsync()).Version);
    }

    [Fact]
    public async Task Of_concurrent_replacements_from_one_version_only_one_wins_W_14_12()
    {
        var design = await SaveDesignAsync();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => TryAsync(scope =>
            scope.Get<StructureDesignService>().SaveAsync(Blueprint($"Version {i}"), design.Info.Id, 1))));

        Assert.Single(outcomes, e => e is null);
        Assert.All(outcomes.Where(e => e is not null), e => Assert.Equal(DataErrorCode.Conflict, e!.Code));
        Assert.Equal(2, (await Designs.GetAsync(design.Info.Id)).Info.Version);
    }

    private async Task<DataException?> TryAsync(Func<UserScope, Task> action)
    {
        await using var scope = H.As(H.UserId);
        try
        {
            await action(scope);
            return null;
        }
        catch (DataException ex)
        {
            return ex;
        }
    }

    [Fact]
    public async Task The_limit_on_unused_designs_holds_under_concurrent_saves_W_14_12()
    {
        for (var i = 0; i < StructureDesignService.MaxUnused - 1; i++)
        {
            await SaveDesignAsync($"Design {i}");
        }

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => TryAsync(scope =>
            scope.Get<StructureDesignService>().SaveAsync(Blueprint($"Last {i}")))));

        Assert.Single(outcomes, e => e is null);
        var listed = await Designs.ListAsync();
        Assert.Equal(StructureDesignService.MaxUnused, listed.Count);
        await FailsAsync(DataErrorCode.Invalid, () => Designs.SaveAsync(Blueprint()));

        // A used design and a replacement don't count against it.
        await H.Universes.CreateFromDesignAsync(listed[0].Id, 1, "Made");
        await Designs.SaveAsync(Blueprint("Room again"));
        await Designs.SaveAsync(Blueprint("Replaced"), listed[1].Id, 1);
    }

    [Fact]
    public async Task Creating_from_a_design_makes_the_universe_and_marks_the_design_used_W_14_12()
    {
        var design = await SaveDesignAsync();
        H.Tick();

        var universe = await H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "  Harbor Street ", "Detectives");

        Assert.Equal(("Harbor Street", "Detectives", UniverseRole.Owner), (universe.Name, universe.Description, universe.Role));
        Assert.Equal(StructureComparison.Normalize(design.Structure), StructureComparison.Normalize(await H.Universes.GetStructureAsync(universe.Id)));
        var used = (await Designs.GetAsync(design.Info.Id)).Info;
        Assert.Equal((universe.Id, universe.CreatedAt), (used.UniverseId!.Value, used.UsedAt!.Value));

        await FailsAsync(DataErrorCode.Invalid, () => H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "Again"));
        await FailsAsync(DataErrorCode.Invalid, () => Designs.SaveAsync(Blueprint(), design.Info.Id, 1));
        Assert.Equal(1, await UniverseCountAsync());
    }

    [Fact]
    public async Task The_users_own_edits_are_used_and_checked_W_14_12()
    {
        var design = await SaveDesignAsync();
        var edited = design.Structure with { NodeTypes = [.. design.Structure.NodeTypes.Select(t => t.Key == "case" ? t with { Name = "Mystery" } : t)] };
        var broken = design.Structure with { ChildRules = [] };

        await FailsAsync(DataErrorCode.InvalidStructure, () => H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "Broken", "", broken));
        await FailsAsync(DataErrorCode.Invalid, () => H.Universes.CreateFromDesignAsync(design.Info.Id, 1, " "));
        Assert.Null((await Designs.GetAsync(design.Info.Id)).Info.UsedAt);

        var universe = await H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "Edited", "", edited);
        Assert.Contains((await H.Universes.GetStructureRowsAsync(universe.Id)).NodeTypes, t => t.Name == "Mystery");
    }

    [Fact]
    public async Task A_design_revised_since_it_was_opened_is_refused_W_14_12()
    {
        var design = await SaveDesignAsync();
        await Designs.SaveAsync(Blueprint("Revised"), design.Info.Id, 1);

        await FailsAsync(DataErrorCode.Conflict, () => H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "Old"));

        Assert.Equal(0, await UniverseCountAsync());
        Assert.Null((await Designs.GetAsync(design.Info.Id)).Info.UsedAt);
    }

    [Fact]
    public async Task Of_concurrent_creates_only_one_universe_is_made_W_14_12()
    {
        var design = await SaveDesignAsync();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => TryAsync(scope =>
            scope.Universes.CreateFromDesignAsync(design.Info.Id, 1, $"Universe {i}"))));

        Assert.Single(outcomes, e => e is null);
        Assert.Equal(1, await UniverseCountAsync());
    }

    [Fact]
    public async Task A_create_that_fails_part_way_leaves_the_design_unused_W_14_12()
    {
        var design = await SaveDesignAsync();
        await using (var db = H.OpenAdminDb())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION test_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'boom'; END $$;
                CREATE TRIGGER test_fail BEFORE INSERT ON "UniverseSettings" FOR EACH ROW EXECUTE FUNCTION test_fail();
                """);
        }

        await Assert.ThrowsAnyAsync<Exception>(() => H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "Doomed"));

        Assert.Equal(0, await UniverseCountAsync());
        var info = (await Designs.GetAsync(design.Info.Id)).Info;
        Assert.Null(info.UsedAt);
        Assert.Null(info.UniverseId);
    }

    [Fact]
    public async Task Deleting_the_universe_or_removing_the_account_is_not_stopped_by_a_design_W_14_12()
    {
        var design = await SaveDesignAsync();
        var universe = await H.Universes.CreateFromDesignAsync(design.Info.Id, 1, "Short lived");
        var otherId = await H.NewUserAsync("Leaving");
        await using (var other = H.As(otherId))
        {
            await other.Get<StructureDesignService>().SaveAsync(Blueprint());
        }

        await using var admin = await AdminAsync();
        await admin.Universes.DeleteAsync(universe.Id);
        await admin.Admin.RetireUserAsync(otherId);

        Assert.Equal(universe.Id, Assert.Single(await Designs.ListAsync()).UniverseId);
    }

    private static Task<List<SharedDesign>> RedeemSqlAsync(ReunionDbContext db, string hash, DateTime now) =>
        db.Database.SqlQueryRaw<SharedDesign>(
            "SELECT out_name AS \"Name\", out_description AS \"Description\", out_definition AS \"Definition\" FROM reunion_redeem_design_code({0}, {1})",
            hash, now).ToListAsync();

    [Fact]
    public async Task A_share_code_gives_each_person_who_redeems_it_their_own_copy_W_14_12()
    {
        await AllowAgentsAsync();
        await using var agent = H.AsAgent(H.UserId, await TokenAsync());
        var design = (await agent.Get<StructureDesignService>().SaveAsync(Blueprint())).Design!;
        var share = await Designs.CreateShareCodeAsync(design.Info.Id, 1);

        Assert.StartsWith("rld_", share.Code, StringComparison.Ordinal);
        Assert.Equal(H.Now + TimeSpan.FromDays(14), share.ExpiresAt);
        Assert.Equal(share.ExpiresAt, await Designs.GetShareExpiryAsync(design.Info.Id));
        await using (var db = H.OpenAdminDb())
        {
            var row = await db.Set<StructureDesign>().SingleAsync();
            Assert.Equal(InviteService.Hash(share.Code), row.ShareHash);
        }

        var copies = new List<StructureDesignDetail>();
        foreach (var name in new[] { "First", "Second" })
        {
            await using var other = H.As(await H.NewUserAsync(name));
            var designs = other.Get<StructureDesignService>();
            var copy = await designs.RedeemShareCodeAsync($"  {share.Code} ");
            Assert.Equal(copy.Info.Id, Assert.Single(await designs.ListAsync()).Id);
            Assert.Null(await designs.GetShareExpiryAsync(copy.Info.Id)); // a copy isn't shared on
            await FailsAsync(DataErrorCode.NotFound, () => designs.GetAsync(design.Info.Id));
            await other.Universes.CreateFromDesignAsync(copy.Info.Id, 1, name);
            copies.Add(copy);
        }

        Assert.All(copies, c =>
        {
            Assert.Equal((design.Info.Name, design.Info.Description, 1, (Guid?)null, (DateTime?)null),
                (c.Info.Name, c.Info.Description, c.Info.Version, c.Info.AgentTokenId, c.Info.UsedAt));
            Assert.Equal(StructureComparison.Normalize(design.Structure), StructureComparison.Normalize(c.Structure));
        });
        Assert.Null((await Designs.GetAsync(design.Info.Id)).Info.UsedAt);
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("revoked")]
    [InlineData("revised")]
    [InlineData("deleted")]
    [InlineData("used")]
    [InlineData("replaced")]
    [InlineData("wrong")]
    [InlineData("not a code")]
    public async Task A_code_that_no_longer_works_gets_the_same_answer_as_a_wrong_one_W_14_12(string how)
    {
        var design = await SaveDesignAsync();
        var id = design.Info.Id;
        var code = (await Designs.CreateShareCodeAsync(id, 1)).Code;
        switch (how)
        {
            case "expired": H.Tick(StructureDesignService.ShareCodeLifetime); break;
            case "revoked": await Designs.RevokeShareCodeAsync(id); break;
            case "revised": await Designs.SaveAsync(Blueprint("Revised"), id, 1); break;
            case "deleted": await Designs.DeleteAsync(id); break;
            case "used": await H.Universes.CreateFromDesignAsync(id, 1, "Mine"); break;
            case "replaced": await Designs.CreateShareCodeAsync(id, 1); break;
            case "wrong": code = "rld_" + InviteService.NewToken().Token; break;
            default: code = "hello"; break;
        }

        await using var other = H.As(await H.NewUserAsync("Other"));
        var refused = await Assert.ThrowsAsync<DataException>(() => other.Get<StructureDesignService>().RedeemShareCodeAsync(code));

        Assert.Equal((DataErrorCode.NotFound, "That code doesn't work. It may be mistyped, expired or withdrawn."), (refused.Code, refused.Message));
        Assert.Empty(await other.Get<StructureDesignService>().ListAsync());
    }

    [Fact]
    public async Task Only_a_person_shares_and_only_their_own_current_design_W_14_12()
    {
        await AllowAgentsAsync();
        var design = await SaveDesignAsync();
        var id = design.Info.Id;
        var code = (await Designs.CreateShareCodeAsync(id, 1)).Code;

        await using var agent = H.AsAgent(H.UserId, await TokenAsync());
        await using var guest = H.As(GuestAccount.UserId);
        foreach (var scope in new[] { agent, guest })
        {
            var designs = scope.Get<StructureDesignService>();
            await DeniedAsync(() => designs.CreateShareCodeAsync(id, 1));
            await DeniedAsync(() => designs.GetShareExpiryAsync(id));
            await DeniedAsync(() => designs.RevokeShareCodeAsync(id));
            await DeniedAsync(() => designs.RedeemShareCodeAsync(code));
        }

        await using var other = H.As(await H.NewUserAsync("Other"));
        var theirs = other.Get<StructureDesignService>();
        await FailsAsync(DataErrorCode.NotFound, () => theirs.CreateShareCodeAsync(id, 1));
        await FailsAsync(DataErrorCode.NotFound, () => theirs.GetShareExpiryAsync(id));
        await FailsAsync(DataErrorCode.NotFound, () => theirs.RevokeShareCodeAsync(id));

        await Designs.SaveAsync(Blueprint("Revised"), id, 1);
        await FailsAsync(DataErrorCode.Conflict, () => Designs.CreateShareCodeAsync(id, 1));
        Assert.Null(await Designs.GetShareExpiryAsync(id));
    }

    [Fact]
    public async Task Raw_SQL_gets_a_design_only_with_a_live_code_and_never_as_nobody_or_the_guest_W_14_12_A_11()
    {
        var design = await SaveDesignAsync();
        var hash = InviteService.Hash((await Designs.CreateShareCodeAsync(design.Info.Id, 1)).Code);
        var strangerId = await H.NewUserAsync("Stranger");
        await using var db = await H.OpenDbAsync();

        db.SetSessionUser(strangerId, false);
        Assert.Equal(design.Info.Name, Assert.Single(await RedeemSqlAsync(db, hash, H.Now)).Name);
        Assert.Empty(await RedeemSqlAsync(db, "no such hash", H.Now));
        Assert.Empty(await RedeemSqlAsync(db, hash, H.Now + StructureDesignService.ShareCodeLifetime));

        // The table stays closed: not even the hash of the code just redeemed can be read or changed.
        Assert.Empty(await db.Database.SqlQueryRaw<string>("SELECT \"ShareHash\" AS \"Value\" FROM \"StructureDesigns\"").ToListAsync());
        Assert.Equal(0, await db.Database.ExecuteSqlRawAsync("UPDATE \"StructureDesigns\" SET \"ShareHash\" = NULL"));

        foreach (Guid? refused in new Guid?[] { null, GuestAccount.UserId })
        {
            db.SetSessionUser(refused, false);
            Assert.Empty(await RedeemSqlAsync(db, hash, H.Now));
        }

        await using var admin = H.OpenAdminDb();
        foreach (var function in new[]
        {
            "reunion_redeem_design_code(text, timestamptz)", "reunion_end_design_shares(uuid)", "reunion_delete_removed_designs(uuid)",
        })
        {
            Assert.False(await admin.Database.SqlQuery<bool>($"SELECT has_function_privilege('public', {function}, 'EXECUTE') AS \"Value\"")
                .SingleAsync(), function);
        }
    }

    [Fact]
    public async Task Listing_designs_does_not_read_their_structures_W_14_12()
    {
        var design = await SaveDesignAsync();
        await using (var db = H.OpenAdminDb())
        {
            // The app's role may now read every column but the structure, so a list that loads it fails.
            await db.Database.ExecuteSqlRawAsync("""
                REVOKE SELECT ON "StructureDesigns" FROM reunion_app;
                GRANT SELECT ("Id", "UserId", "AgentTokenId", "Name", "Description", "Version", "CreatedAt", "UpdatedAt", "UsedAt", "UniverseId")
                    ON "StructureDesigns" TO reunion_app;
                """);
        }

        Assert.Equal(design.Info, Assert.Single(await Designs.ListAsync()));
    }

    [Fact]
    public async Task Redeeming_counts_against_the_limit_on_unused_designs_W_14_12()
    {
        var shared = await SaveDesignAsync();
        var code = (await Designs.CreateShareCodeAsync(shared.Info.Id, 1)).Code;
        for (var i = 1; i < StructureDesignService.MaxUnused - 1; i++)
        {
            await SaveDesignAsync($"Design {i}");
        }

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => TryAsync(scope =>
            scope.Get<StructureDesignService>().RedeemShareCodeAsync(code))));

        Assert.Single(outcomes, e => e is null);
        Assert.All(outcomes.Where(e => e is not null), e => Assert.Equal(DataErrorCode.Invalid, e!.Code));
        Assert.Equal(StructureDesignService.MaxUnused, (await Designs.ListAsync()).Count);
    }

    [Fact]
    public async Task A_shared_design_is_checked_again_when_redeemed_W_14_12()
    {
        var design = await SaveDesignAsync();
        var code = (await Designs.CreateShareCodeAsync(design.Info.Id, 1)).Code;
        await using (var db = H.OpenAdminDb())
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE \"StructureDesigns\" SET \"Definition\" = '{{}}'");
        }

        await using var other = H.As(await H.NewUserAsync("Other"));
        await FailsAsync(DataErrorCode.InvalidStructure, () => other.Get<StructureDesignService>().RedeemShareCodeAsync(code));
        Assert.Empty(await other.Get<StructureDesignService>().ListAsync());
    }
}
