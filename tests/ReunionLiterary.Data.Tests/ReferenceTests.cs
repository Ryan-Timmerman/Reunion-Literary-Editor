using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>A.4 "Add reference", "Remove reference"; references are snapshottable (design goal 7).</summary>
public abstract class ReferenceTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ReferenceTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ReferenceTests(server);

    [Fact]
    public async Task Concepts_can_appear_in_books_and_books_see_backlinks_F24()
    {
        var (u, book, person) = await CreateBookAndPersonAsync();

        var reference = await H.References.AddAsync(person, book, u.ReferenceTypes["appearsIn"]);

        Assert.Equal(reference.Id, Assert.Single(await H.References.GetOutgoingAsync(person)).Id);
        Assert.Equal(reference.Id, Assert.Single(await H.References.GetIncomingAsync(book)).Id);
    }

    [Fact]
    public async Task References_not_allowed_by_the_rules_are_refused()
    {
        var (u, book, person) = await CreateBookAndPersonAsync();

        await AssertFailsAsync(DataErrorCode.ReferenceNotAllowed, () => H.References.AddAsync(book, person, u.ReferenceTypes["appearsIn"]));
    }

    [Fact]
    public async Task A_live_duplicate_is_refused_but_a_removed_link_can_be_added_again()
    {
        var (u, book, person) = await CreateBookAndPersonAsync();
        var first = await H.References.AddAsync(person, book, u.ReferenceTypes["appearsIn"]);

        await AssertFailsAsync(DataErrorCode.DuplicateReference, () => H.References.AddAsync(person, book, u.ReferenceTypes["appearsIn"]));

        H.Tick();
        await H.References.RemoveAsync(first.Id);
        H.Tick();
        var second = await H.References.AddAsync(person, book, u.ReferenceTypes["appearsIn"]);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public async Task A_snapshot_shows_exactly_the_links_that_existed_then_goal7()
    {
        var (u, book, person) = await CreateBookAndPersonAsync();
        var before = H.Tick();
        H.Tick();
        var reference = await H.References.AddAsync(person, book, u.ReferenceTypes["appearsIn"]);
        var during = H.Tick();
        H.Tick();
        await H.References.RemoveAsync(reference.Id);

        Assert.Empty(await H.References.GetOutgoingAsync(person, before));
        Assert.Single(await H.References.GetOutgoingAsync(person, during));
        Assert.Empty(await H.References.GetOutgoingAsync(person));
        var history = await H.References.GetOutgoingAsync(person, during);
        Assert.Equal(H.UserId, history[0].CreatedBy);
    }

    [Fact]
    public async Task Deleting_a_node_ends_its_references_A4()
    {
        var (u, book, person) = await CreateBookAndPersonAsync();
        await H.References.AddAsync(person, book, u.ReferenceTypes["appearsIn"]);
        var during = H.Tick();
        H.Tick();

        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(person))!.RevisionId);

        Assert.Empty(await H.References.GetIncomingAsync(book));
        var ended = Assert.Single(await H.References.GetIncomingAsync(book, during));
        Assert.NotNull(ended.ValidTo);
        Assert.Equal(H.UserId, (await H.References.GetIncomingAsync(book, during))[0].CreatedBy);
    }

    [Fact]
    public async Task Cross_references_go_from_documents_to_anything_F50()
    {
        var (u, book, person) = await CreateBookAndPersonAsync();
        var document = await H.Nodes.CreateAsync(person, u.Types["planningDocument"]);

        await H.References.AddAsync(document.NodeId, book, u.ReferenceTypes["crossReference"]);
        await AssertFailsAsync(DataErrorCode.ReferenceNotAllowed, () => H.References.AddAsync(person, book, u.ReferenceTypes["crossReference"]));
    }

    private async Task<(ClassicUniverse U, Guid Book, Guid Person)> CreateBookAndPersonAsync()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        return (u, book.NodeId, person.NodeId);
    }
}
