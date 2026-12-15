using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>F-91: the delete log, one entry per delete action, and its link to undelete (W-10).</summary>
public abstract class DeleteLogTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : DeleteLogTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : DeleteLogTests(server);

    [Fact]
    public async Task A_delete_is_one_entry_with_what_went_with_it_inside_F91()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Opening");
        H.Tick();
        var deletedAt = H.Tick();
        await H.Nodes.DeleteAsync(book.RevisionId);

        var action = Assert.Single(await H.Snapshots.GetDeleteActionsAsync(u.Id));

        Assert.Equal(book.NodeId, action.NodeId);
        Assert.Equal("Book", action.Name);
        Assert.Equal(u.Types["book"], action.NodeTypeId);
        Assert.Equal(book.ParentNodeId, action.ParentNodeId);
        Assert.Equal(deletedAt, action.DeletedAt);
        Assert.Equal(H.UserId, action.DeletedBy);
        Assert.False(action.IsRestored);
        Assert.Equal(["New Chapter", "Opening", "Story Text"], action.Items.Select(i => i.Name).Order());
        Assert.Contains(scene.NodeId, action.Items.Select(i => i.NodeId));
        Assert.Equal(chapter.NodeId, action.Items.Single(i => i.Name == "Opening").ParentNodeId);
    }

    [Fact]
    public async Task An_earlier_delete_is_its_own_entry_and_stays_out_of_a_later_one_F91()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        var earlier = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Deleted earlier");
        H.Tick();
        await H.Nodes.DeleteAsync(earlier.RevisionId);
        H.Tick();
        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(book.NodeId))!.RevisionId);

        var actions = await H.Snapshots.GetDeleteActionsAsync(u.Id);

        Assert.Equal(["Book", "Deleted earlier"], actions.Select(a => a.Name)); // newest first
        Assert.Equal(["New Chapter"], actions[0].Items.Select(i => i.Name));
        Assert.Equal(chapter.NodeId, actions[1].ParentNodeId); // it was in a chapter that was deleted afterwards
        Assert.Equal(["Story Text"], actions[1].Items.Select(i => i.Name)); // only what went with it: its auto-created story text
    }

    [Fact]
    public async Task Restoring_a_deletion_that_was_replaced_by_a_newer_one_since_the_log_was_shown_is_a_conflict_F91_W10()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        H.Tick();
        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(book.NodeId))!.RevisionId);
        var shown = Assert.Single(await H.Snapshots.GetDeleteActionsAsync(u.Id)); // the log as a page saw it: the book and its chapter
        H.Tick();
        var back = await H.Nodes.UndeleteAsync(book.NodeId);
        H.Tick();
        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(chapter.NodeId))!.RevisionId);
        H.Tick();
        await H.Nodes.DeleteAsync(back.RevisionId); // deleted again, now with a chapter that was already gone

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Nodes.UndeleteAsync(book.NodeId, shown.DeletedAt));

        Assert.True((await H.Snapshots.GetNodeAsync(book.NodeId))!.IsDeleted); // nothing was brought back
        var current = (await H.Snapshots.GetDeleteActionsAsync(u.Id)).Single(a => a.NodeId == book.NodeId && !a.IsRestored);
        var restored = await H.Nodes.UndeleteAsync(book.NodeId, current.DeletedAt); // the deletion it was shown now
        Assert.False(restored.IsDeleted);
    }

    [Fact]
    public async Task A_restored_entry_says_when_and_stays_in_the_log_and_a_new_delete_is_a_new_entry_F91_W10()
    {
        var u = await H.CreateClassicAsync();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ada");
        H.Tick();
        await H.Nodes.DeleteAsync(person.RevisionId);
        var restoredAt = H.Tick();
        var back = await H.Nodes.UndeleteAsync(person.NodeId);

        var action = Assert.Single(await H.Snapshots.GetDeleteActionsAsync(u.Id));
        Assert.True(action.IsRestored);
        Assert.Equal(restoredAt, action.RestoredAt);
        Assert.Equal(H.UserId, action.RestoredBy);

        H.Tick();
        await H.Nodes.DeleteAsync(back.RevisionId);

        var actions = await H.Snapshots.GetDeleteActionsAsync(u.Id);
        Assert.Equal(2, actions.Count);
        Assert.False(actions[0].IsRestored); // the newest delete is the one still in force
        Assert.True(actions[1].IsRestored);
        Assert.Null(actions[0].RestoredBy);
    }

    [Fact]
    public async Task Nothing_deleted_is_an_empty_log_and_live_nodes_never_appear_F91()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ada");

        Assert.Empty(await H.Snapshots.GetDeleteActionsAsync(u.Id));
    }

    [Fact]
    public async Task Who_deleted_it_is_recorded_per_entry_F91()
    {
        var u = await H.CreateClassicAsync();
        var ada = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ada");
        var bob = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Bob");
        H.Tick();
        await H.Nodes.DeleteAsync(ada.RevisionId);
        var other = await H.NewUserAsync("Other");
        await using var scope = H.As(other, isServerAdmin: true);
        H.Tick();
        await scope.Nodes.DeleteAsync(bob.RevisionId);

        var actions = await H.Snapshots.GetDeleteActionsAsync(u.Id);

        Assert.Equal([other, H.UserId], actions.Select(a => a.DeletedBy));
    }

    private async Task<(NodeSnapshot Book, NodeSnapshot Chapter)> CreateChapterAsync(ClassicUniverse u)
    {
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Book");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"]);
        return (book, chapter);
    }
}
