using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Sqlite;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Two writes at once must give the same result as one after the other (A.1 "Concurrent writes").
/// <see cref="GateClock"/> holds each write between its checks and its changes until the other one
/// gets there too, which is exactly where an unserialized pair goes wrong.
/// </summary>
public abstract class ConcurrencyTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ConcurrencyTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ConcurrencyTests(server);

    private GateClock Gate => (GateClock)H.Get<TimeProvider>();

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<TimeProvider>(new GateClock((TestClock)services.Last(d => d.ServiceType == typeof(TimeProvider)).ImplementationInstance!));

    [Fact]
    public async Task Two_moves_at_once_cannot_make_a_cycle_A4()
    {
        var (root, folder) = await FoldersAsync();
        var a = await H.Nodes.CreateAsync(root, folder, "A");
        var b = await H.Nodes.CreateAsync(root, folder, "B");
        H.Tick();

        Gate.Arm(2);
        var outcomes = await Task.WhenAll(
            OutcomeAsync(() => H.Nodes.MoveAsync(a.RevisionId, b.NodeId)),
            OutcomeAsync(() => H.Nodes.MoveAsync(b.RevisionId, a.NodeId)));

        Assert.Single(outcomes, o => o is null);
        Assert.Single(outcomes, o => o == DataErrorCode.Cycle);
        var tree = (await H.Snapshots.GetSubtreeAsync(root)).Select(n => n.Node.Name);
        Assert.Contains("A", tree);
        Assert.Contains("B", tree);
    }

    [Fact]
    public async Task A_node_created_while_its_ancestor_is_deleted_is_not_left_live_A4()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"]);
        H.Tick();

        Gate.Arm(2);
        await Task.WhenAll(
            OutcomeAsync(() => H.Nodes.DeleteAsync(book.RevisionId)),
            OutcomeAsync(() => H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"])));

        Assert.True((await H.Snapshots.GetNodeAsync(chapter.NodeId))!.IsDeleted);
        Assert.Empty(await H.Snapshots.GetChildrenAsync(chapter.NodeId));
        Assert.DoesNotContain(await H.Snapshots.GetUniverseNodesAsync(u.Id), n => n.NodeTypeId == u.Types["scene"]);
    }

    [Fact]
    public async Task A_reference_added_while_its_target_is_deleted_is_not_left_live_A4()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        H.Tick();

        Gate.Arm(2);
        await Task.WhenAll(
            OutcomeAsync(() => H.Nodes.DeleteAsync(book.RevisionId)),
            OutcomeAsync(() => H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"])));

        Assert.Empty(await H.References.GetOutgoingAsync(person.NodeId));
    }

    [Fact]
    public async Task Two_appends_at_once_get_different_sort_keys_A6()
    {
        var u = await H.CreateClassicAsync();

        Gate.Arm(2);
        var outcomes = await Task.WhenAll(
            OutcomeAsync(() => H.Nodes.CreateAsync(u.Root, u.Types["person"], "P1")),
            OutcomeAsync(() => H.Nodes.CreateAsync(u.Root, u.Types["person"], "P2")));

        Assert.All(outcomes, o => Assert.Null(o));
        var keys = (await H.Snapshots.GetChildrenAsync(u.Root)).Select(n => n.Sort).ToList();
        Assert.Equal(2, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Deleting_after_the_clock_went_back_never_ends_a_reference_before_it_began_A1()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        H.Clock.SetUtcNow(DataHarness.Start.AddHours(1));
        await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
        H.Clock.SetUtcNow(DataHarness.Start.AddMinutes(1)); // the clock is corrected backwards

        await H.Nodes.DeleteAsync(person.RevisionId);

        var reference = Assert.Single(await H.References.GetOutgoingAsync(person.NodeId, DataHarness.Start.AddHours(1).UtcDateTime));
        Assert.True(reference.ValidTo > reference.ValidFrom);
    }

    [Fact]
    public async Task Subtrees_larger_than_SQLites_parameter_limit_can_be_read_and_deleted()
    {
        const int books = 33_000; // SQLite allows 32,766 parameters per statement
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        await AddBooksDirectlyAsync(u, series.NodeId, books);

        Assert.Equal(books + 1, (await H.Snapshots.GetSubtreeAsync(series.NodeId)).Count);

        await H.Nodes.DeleteAsync(series.RevisionId);
        Assert.Empty(await H.Snapshots.GetChildrenAsync(u.Root));
        Assert.Equal(books + 1, (await H.Snapshots.GetDeleteLogAsync(u.Id)).Count);
    }

    /// <summary>Inserts many books in one save, without the services (which would take minutes).</summary>
    private async Task AddBooksDirectlyAsync(ClassicUniverse u, Guid seriesId, int count)
    {
        await using var db = await H.OpenDbAsync();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        string? sort = null;
        var now = H.Now;
        for (var i = 0; i < count; i++)
        {
            sort = SortKey.Between(sort, null);
            var id = Guid.CreateVersion7();
            db.Nodes.Add(new Node { Id = id, UniverseId = u.Id, NodeTypeId = u.Types["book"], CreatedAt = now, CreatedBy = H.UserId });
            db.NodeRevisions.Add(new NodeRevision
            {
                Id = Guid.CreateVersion7(), NodeId = id, UniverseId = u.Id, ParentNodeId = seriesId,
                Name = "Book", Description = "", Sort = sort, ValidFrom = now, EditedBy = H.UserId,
            });
        }

        await db.SaveChangesAsync();
    }

    private async Task<(Guid Root, Guid Folder)> FoldersAsync()
    {
        var structure = BuiltInTemplates.Blank.Structure with
        {
            NodeTypes = [.. BuiltInTemplates.Blank.Structure.NodeTypes, new NodeTypeDefinition
            {
                Key = "folder", Name = "Folder", PluralName = "Folders", DefaultNewName = "New Folder", ColorHex = "#123456",
            }],
            ChildRules = [.. BuiltInTemplates.Blank.Structure.ChildRules,
                new ChildRuleDefinition { ParentKey = "universe", ChildKey = "folder" },
                new ChildRuleDefinition { ParentKey = "folder", ChildKey = "folder" }],
        };
        var universe = await H.Universes.CreateAsync("Folders", structure);
        var folder = (await H.Universes.GetStructureRowsAsync(universe.Id)).NodeTypes.Single(t => t.Key == "folder").Id;
        return (universe.RootNodeId, folder);
    }

    /// <summary>Null if the write succeeded, else the code it was refused with.</summary>
    private static async Task<DataErrorCode?> OutcomeAsync(Func<Task> write)
    {
        try
        {
            await Task.Run(write);
            return null;
        }
        catch (DataException ex)
        {
            return ex.Code;
        }
    }
}

/// <summary>
/// Holds the first N clock reads until N threads have made one, or a second has passed. Every write
/// service reads the clock first in <c>WriteTime</c>, after its checks and before its changes. If the
/// writes are serialized, the second one waits for the lock instead and the gate times out harmlessly.
/// </summary>
#pragma warning disable CA1001 // The gate lives as long as the test's service provider.
public sealed class GateClock(TestClock inner) : TimeProvider
#pragma warning restore CA1001
{
    private CountdownEvent? _gate;
    private int _remaining;

    public void Arm(int parties)
    {
        _gate = new CountdownEvent(parties);
        _remaining = parties;
    }

    public override DateTimeOffset GetUtcNow()
    {
        if (_gate is { } gate && Interlocked.Decrement(ref _remaining) >= 0)
        {
            gate.Signal();
            gate.Wait(TimeSpan.FromSeconds(1));
        }

        return inner.GetUtcNow();
    }
}

/// <summary>How hosts register the data layer.</summary>
public sealed class RegistrationTests
{
    [Fact]
    public void A_host_without_an_html_cleaner_fails_instead_of_storing_raw_html_F41()
    {
        var services = new ServiceCollection();
        services.AddScoped<ICurrentUser>(_ => new FixedCurrentUser(Guid.CreateVersion7()));
        services.AddReunionSqlite("Data Source=never-opened.db");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var ex = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<NodeService>());
        Assert.Contains(nameof(Core.Text.IHtmlCleaner), ex.Message, StringComparison.Ordinal);
    }
}
