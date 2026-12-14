using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Sharing under concurrent change (A.1 "Concurrent writes", A.2 <c>UniverseAccess</c>). PostgreSQL only: the access tables aren't in the
/// SQLite model.
/// </summary>
public sealed class SharingConcurrencyTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    [Fact]
    public async Task Many_changes_at_once_leave_UniverseAccess_equal_to_the_rules_applied_to_the_source_rows_A_2()
    {
        var u = await H.CreateClassicAsync();
        var admin = await H.NewUserAsync("Admin");
        var people = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            people.Add(await H.NewUserAsync($"Person {i}"));
        }

        var groups = new List<Guid>();
        await using (var asAdmin = H.As(admin, isServerAdmin: true))
        {
            for (var i = 0; i < 3; i++)
            {
                groups.Add((await asAdmin.Groups.CreateAsync($"Group {i}")).Id);
            }
        }

        // Fifty operations at the same time (an administrator may change any grant, W-03.6): grants to people, groups and everyone, members joining and leaving.
        var random = new Random(20261214);
        var roles = new[] { UniverseRole.Viewer, UniverseRole.Editor, UniverseRole.Manager };
        var operations = Enumerable.Range(0, 50).Select(_ => (Kind: random.Next(5), Person: people[random.Next(people.Count)],
            Group: groups[random.Next(groups.Count)], Role: roles[random.Next(roles.Length)], Block: random.Next(4) == 0)).ToList();
        var succeeded = 0;
        await Task.WhenAll(operations.Select(async op =>
        {
            try
            {
                await using var asAdmin = H.As(admin, isServerAdmin: true);
                switch (op.Kind)
                {
                    case 0:
                        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.User, op.Person, op.Block ? UniverseRole.None : op.Role);
                        break;
                    case 1:
                        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Group, op.Group, op.Role);
                        break;
                    case 2:
                        await asAdmin.Sharing.SetGrantAsync(u.Id, GrantAudienceType.Everyone, null, UniverseRole.Viewer);
                        break;
                    case 3:
                        await asAdmin.Groups.AddMemberAsync(op.Group, op.Person);
                        break;
                    default:
                        await asAdmin.Groups.RemoveMemberAsync(op.Group, op.Person);
                        break;
                }

                Interlocked.Increment(ref succeeded);
            }
            catch (DataException)
            {
                // A member added twice, a removal of someone who isn't one: refused, which leaves the data as it was.
            }
        }));

        // Most of the fifty must really have run: a test that passes when every operation is refused proves nothing.
        Assert.True(succeeded >= 25, $"Only {succeeded} of 50 operations succeeded.");

        await using var db = H.OpenAdminDb();
        var owner = (await db.Universes.AsNoTracking().SingleAsync(x => x.Id == u.Id)).OwnerUserId;
        var grants = await db.Set<UniverseGrant>().AsNoTracking().Where(g => g.UniverseId == u.Id && g.ValidTo == null).ToListAsync();
        var memberships = await db.Set<GroupMembership>().AsNoTracking().Where(m => m.ValidTo == null).ToListAsync();
        var stored = await db.Set<UniverseAccessRow>().AsNoTracking().Where(r => r.UniverseId == u.Id).ToDictionaryAsync(r => r.UserId, r => r.Role);
        var users = await db.Users.AsNoTracking().Select(x => x.Id).ToListAsync();

        foreach (var user in users)
        {
            var groupIds = memberships.Where(m => m.UserId == user).Select(m => m.GroupId).ToHashSet();
            var expected = AccessRules.Effective(owner, user, grants.Select(g => new GrantEntry(g.AudienceType, g.AudienceId, g.Role)), groupIds).Role;
            Assert.Equal(expected, stored.GetValueOrDefault(user, UniverseRole.None));
        }
    }

    [Fact]
    public async Task A_viewer_is_refused_at_once_even_while_another_writer_holds_the_universe_lock_W_03_2()
    {
        var u = await H.CreateClassicAsync();
        var viewer = await H.NewUserAsync("Viewer");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, viewer, UniverseRole.Viewer);

        // Another session holds the write lock (the same advisory lock a write takes right after beginning its transaction).
        var key = BitConverter.ToInt64(u.Id.ToByteArray(), 8);
        await using var holder = new NpgsqlConnection(H.AdminConnectionString);
        await holder.OpenAsync();
        await using (var cmd = new NpgsqlCommand($"SELECT pg_advisory_lock({key})", holder))
        {
            await cmd.ExecuteNonQueryAsync();
        }

        await using var asViewer = H.As(viewer);
        var attempt = asViewer.Nodes.CreateAsync(u.Root, u.Types["series"]);

        // Refused within the time limit, not queued behind the lock (WaitAsync throws TimeoutException if it were).
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => attempt.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Writers_with_the_right_to_write_wait_for_the_lock_and_then_succeed_A_1()
    {
        var u = await H.CreateClassicAsync();
        var editor = await H.NewUserAsync("Editor");
        await H.Sharing().SetGrantAsync(u.Id, GrantAudienceType.User, editor, UniverseRole.Editor);

        var key = BitConverter.ToInt64(u.Id.ToByteArray(), 8);
        await using var holder = new NpgsqlConnection(H.AdminConnectionString);
        await holder.OpenAsync();
        await using (var cmd = new NpgsqlCommand($"SELECT pg_advisory_lock({key})", holder))
        {
            await cmd.ExecuteNonQueryAsync();
        }

        await using var asEditor = H.As(editor);
        var attempt = asEditor.Nodes.CreateAsync(u.Root, u.Types["series"]);
        await Task.Delay(300);
        Assert.False(attempt.IsCompleted); // queued behind the lock

        await using (var release = new NpgsqlCommand($"SELECT pg_advisory_unlock({key})", holder))
        {
            await release.ExecuteNonQueryAsync();
        }

        Assert.NotNull(await attempt.WaitAsync(TimeSpan.FromSeconds(10)));
    }
}
