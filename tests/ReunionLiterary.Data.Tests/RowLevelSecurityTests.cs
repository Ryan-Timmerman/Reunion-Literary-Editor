using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Runtime.CompilerServices;
using Npgsql;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Row-level security as the backstop behind the app's checks (A.11, W-03.10). The app connects as <c>reunion_app</c>, who isn't
/// a superuser, so the policies really apply; <see cref="DataHarness.OpenAdminDb"/> looks at what is stored without them.
/// </summary>
public sealed class RowLevelSecurityTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    private static readonly string[] ContentTables =
    [
        "Nodes", "NodeRevisions", "DocumentRevisions", "NodeReferences", "DocumentVersionTags", "UniverseSettings", "TagPalette",
        "UniverseViews", "NodeTypes", "NodeTypeChildRules", "ReferenceTypes", "ReferenceTypeRules", "DocumentAutoSaves",
    ];

    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    /// <summary>A context that acts for <paramref name="userId"/> as the app's own would (or for no one).</summary>
    private static ReunionDbContext ContextFor(UserScope scope, Guid? userId, bool isAdmin = false)
    {
        var db = scope.Get<IDbContextFactory<ReunionDbContext>>().CreateDbContext();
        db.SetSessionUser(userId, isAdmin);
        return db;
    }

    private static async Task<long> CountAsync(ReunionDbContext db, string table) =>
        (await db.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM \"{table}\"".ToFormattable()).ToListAsync()).Single();

    [Fact]
    public async Task The_app_role_is_not_a_superuser_and_does_not_bypass_policies_A_11()
    {
        await using var db = await H.OpenDbAsync();
        var flags = await db.Database.SqlQuery<int>(
            $"SELECT (CASE WHEN rolsuper OR rolbypassrls THEN 1 ELSE 0 END) AS \"Value\" FROM pg_roles WHERE rolname = current_user").ToListAsync();
        Assert.Equal(0, flags.Single());
    }

    [Fact]
    public async Task An_owner_can_do_everything_the_app_does_under_the_policies_A_11()
    {
        var u = await H.CreateClassicAsync("Saga");
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Kaladin");
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        H.Tick();
        var edited = await H.Nodes.EditAsync(person.RevisionId, new NodeEdit("Kal", "A soldier", person.Tag));
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "The Way of Kings");
        await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
        var document = (await H.Documents.GetAsync(outline.NodeId))!;
        H.Tick();
        var saved = await H.Documents.SaveAsync(document.RevisionId, "<p>Hello there</p>");
        Assert.True(await H.Documents.AutoSaveAsync(saved.RevisionId, "<p>Hello again</p>"));
        await H.Settings.SetSettingAsync(u.Id, UniverseSettingKeys.IsProtected, "true");
        H.Tick();
        await H.Nodes.MoveAsync(outline.RevisionId, book.NodeId);
        await H.Nodes.DeleteAsync(edited.RevisionId);
        H.Tick();
        await H.Nodes.UndeleteAsync(person.NodeId);
        await H.Universes.ArchiveAsync(u.Id);
        await H.Universes.UnarchiveAsync(u.Id);
        await H.Universes.GetActivityAsync([u.Id]);
        await H.Universes.GetStructureAsync(u.Id);
        Assert.Equal("Saga", (await H.Universes.GetAsync(u.Id)).Name);
        Assert.Single(await H.Universes.ListAsync());
    }

    [Fact]
    public async Task A_stranger_gets_no_rows_through_EF_or_raw_SQL_A_11()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var stranger = await H.NewUserAsync("Stranger");
        await using var them = H.As(stranger);
        await using var db = ContextFor(them, stranger);

        Assert.Empty(await db.NodeRevisions.ToListAsync());
        Assert.Empty(await db.Universes.ToListAsync());
        foreach (var table in ContentTables)
        {
            Assert.Equal(0, await CountAsync(db, table));
        }
    }

    [Fact]
    public async Task A_connection_with_no_user_gets_no_rows_from_any_content_table_A_11()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        await using var them = H.As(Guid.CreateVersion7());
        await using var db = ContextFor(them, userId: null);

        foreach (var table in ContentTables.Concat(["Universes", "UniverseGrants", "UniverseAccess", "Groups", "GroupMemberships", "Users", "UserPreferences"]))
        {
            Assert.Equal(0, await CountAsync(db, table));
        }
    }

    [Fact]
    public async Task A_pooled_connection_does_not_carry_the_previous_users_identity_A_11()
    {
        var u = await H.CreateClassicAsync();
        await using var me = H.As(H.UserId);
        await using (var first = ContextFor(me, H.UserId))
        {
            Assert.True(await CountAsync(first, "NodeRevisions") > 0);
        }

        await using var nobody = ContextFor(me, userId: null);
        Assert.Equal(0, await CountAsync(nobody, "NodeRevisions"));
        Assert.NotEqual(Guid.Empty, u.Id);
    }

    [Fact]
    public async Task A_viewer_cannot_write_even_by_going_around_the_services_A_11()
    {
        var u = await H.CreateClassicAsync();
        var viewer = await H.NewUserAsync("Viewer");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, viewer, UniverseRole.Viewer);
        await using var them = H.As(viewer);
        await using var db = ContextFor(them, viewer);

        Assert.True(await db.NodeRevisions.AnyAsync()); // they can read
        var now = H.Now.AddMinutes(1);
        var closed = await db.NodeRevisions.Where(r => r.UniverseId == u.Id && r.ValidTo == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ValidTo, now));
        Assert.Equal(0, closed);

        db.Nodes.Add(new Node { Id = Guid.CreateVersion7(), UniverseId = u.Id, NodeTypeId = u.Types["series"], CreatedAt = now, CreatedBy = viewer });
        var failure = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(failure.InnerException).SqlState);
    }

    [Fact]
    public async Task Nobody_can_write_UniverseAccess_directly_only_the_recompute_does_A_11()
    {
        var u = await H.CreateClassicAsync();
        await using var me = H.As(H.UserId);
        await using var db = ContextFor(me, H.UserId, isAdmin: true);

        db.Set<UniverseAccessRow>().Add(new UniverseAccessRow { UserId = H.UserId, UniverseId = u.Id, Role = UniverseRole.Owner });
        await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task An_admin_sees_a_universes_row_but_no_content_until_a_recorded_self_grant_A_11()
    {
        var u = await H.CreateClassicAsync("Secret");
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Hidden series");
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);
        await using (var db = ContextFor(asAdmin, admin, isAdmin: true))
        {
            Assert.Equal(1, await CountAsync(db, "Universes"));
            Assert.Equal(0, await CountAsync(db, "NodeRevisions"));
            Assert.Equal(0, await CountAsync(db, "DocumentRevisions"));
        }

        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.User, admin, UniverseRole.Viewer);
        await using (var db = ContextFor(asAdmin, admin, isAdmin: true))
        {
            Assert.True(await CountAsync(db, "NodeRevisions") > 0);
        }
    }

    [Fact]
    public async Task Revoking_a_grant_removes_access_in_the_same_transaction_A_11()
    {
        var u = await H.CreateClassicAsync();
        var kid = await H.NewUserAsync("Kid");
        var grant = await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, kid, UniverseRole.Editor);
        await using var them = H.As(kid);
        await using (var db = ContextFor(them, kid))
        {
            Assert.True(await CountAsync(db, "NodeRevisions") > 0);
        }

        await H.Get<SharingService>().RemoveGrantAsync(u.Id, grant.Id);
        await using (var db = ContextFor(them, kid))
        {
            Assert.Equal(0, await CountAsync(db, "NodeRevisions"));
        }
    }

    [Fact]
    public async Task A_users_drafts_and_preferences_are_theirs_alone_A_11()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        var document = (await H.Documents.GetAsync(outline.NodeId))!;
        Assert.True(await H.Documents.AutoSaveAsync(document.RevisionId, "<p>mine</p>"));
        var editor = await H.NewUserAsync("Editor");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, editor, UniverseRole.Editor);
        await using var them = H.As(editor);
        await using var db = ContextFor(them, editor);

        Assert.True(await CountAsync(db, "NodeRevisions") > 0);
        Assert.Equal(0, await CountAsync(db, "DocumentAutoSaves"));
    }

    [Fact]
    public async Task Only_an_admin_deletes_a_universe_and_needs_no_access_to_it_A_11()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var admin = await H.NewUserAsync("Admin");
        await using var asAdmin = H.As(admin, isServerAdmin: true);

        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Universes.DeleteAsync(u.Id));
        await asAdmin.Universes.DeleteAsync(u.Id);

        await using var real = H.OpenAdminDb();
        Assert.False(await real.Universes.AnyAsync(x => x.Id == u.Id));
        Assert.False(await real.NodeRevisions.AnyAsync(x => x.UniverseId == u.Id));
        Assert.False(await real.Set<UniverseAccessRow>().AnyAsync(x => x.UniverseId == u.Id));
    }

    [Fact]
    public async Task Search_is_indexed_under_the_policies_and_only_readers_can_use_it_A8_A_11()
    {
        // Everything is written as reunion_app: the universe's first nodes before its owner has an access row, then edits and saves.
        var u = await H.CreateClassicAsync("Saga");
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Kaladin");
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Notes");
        var outline = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Outline");
        H.Tick();
        await H.Nodes.EditAsync(person.RevisionId, new NodeEdit("Kaladin", "A bridgeman", person.Tag));
        H.Tick();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(outline.NodeId))!.RevisionId, "<p>The storm is coming.</p>");

        Assert.Single((await H.Search.SearchAsync(new SearchRequest(u.Id, "bridgeman"))).Names);
        Assert.Single((await H.Search.SearchAsync(new SearchRequest(u.Id, "storm"))).Documents);

        // A Viewer reads the index the owner wrote; someone with no access can't search at all.
        var viewer = await H.NewUserAsync("Viewer");
        var stranger = await H.NewUserAsync("Stranger");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, viewer, UniverseRole.Viewer);
        await using (var asViewer = H.As(viewer))
        {
            var found = await asViewer.Get<SearchService>().SearchAsync(new SearchRequest(u.Id, "storm"));
            Assert.Single(found.Documents);
        }

        await using var asStranger = H.As(stranger);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(
            () => asStranger.Get<SearchService>().SearchAsync(new SearchRequest(u.Id, "storm")));
    }

    [Fact]
    public async Task The_SQL_lock_key_matches_the_one_the_app_takes_A_1()
    {
        var id = Guid.CreateVersion7();
        await using var db = await H.OpenDbAsync();
        var key = (await db.Database.SqlQuery<long>($"SELECT reunion_lock_key({id}) AS \"Value\"").ToListAsync()).Single();
        Assert.Equal(BitConverter.ToInt64(id.ToByteArray(), 8), key);
    }
}

internal static class FormattableExtensions
{
    /// <summary>A trusted, fixed SQL string (a table name from a list in the test) as the <see cref="FormattableString"/> EF wants.</summary>
    public static FormattableString ToFormattable(this string sql) => FormattableStringFactory.Create(sql);
}
