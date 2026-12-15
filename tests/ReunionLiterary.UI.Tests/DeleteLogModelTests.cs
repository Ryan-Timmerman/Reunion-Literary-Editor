using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>What the delete log shows and offers (F-91, W-10), decided in C#: where an item was, what went with it, and whether it can come back.</summary>
public sealed class DeleteLogModelTests : IAsyncLifetime
{
    private LocalApp _app = default!;
    private UniverseSummary _universe = default!;
    private IReadOnlyDictionary<string, Guid> _types = default!;

    public async ValueTask InitializeAsync()
    {
        _app = await LocalApp.CreateAsync();
        (_universe, _types) = await _app.CreateClassicAsync();
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private NodeService Nodes => _app.Get<NodeService>();

    private async Task<DeleteLogModel> LogAsync()
    {
        var model = await _app.LoadAsync(_universe.Id);
        var actions = await _app.Get<SnapshotService>().GetDeleteActionsAsync(_universe.Id);
        var names = await _app.Get<UserService>().GetDisplayNamesAsync(DeleteLogModel.UserIds(actions));
        return new DeleteLogModel(model, actions, names);
    }

    private async Task DeleteAsync(NodeSnapshot node) =>
        await Nodes.DeleteAsync((await _app.Get<SnapshotService>().GetNodeAsync(node.NodeId))!.RevisionId);

    [Fact]
    public async Task An_entry_says_where_it_was_and_what_went_with_it_F91()
    {
        var series = await Nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        var book = await Nodes.CreateAsync(series.NodeId, _types["book"], "Oathbringer");
        var chapter = await Nodes.CreateAsync(book.NodeId, _types["chapter"], "Prologue");
        await Nodes.CreateAsync(chapter.NodeId, _types["scene"], "The Wall");
        await Nodes.CreateAsync(chapter.NodeId, _types["scene"], "The Gate");
        await DeleteAsync(book);

        var row = Assert.Single((await LogAsync()).Rows);

        Assert.Equal("Book", row.TypeName);
        Assert.Equal("Oathbringer", row.Action.Name);
        Assert.Equal(["Text Library", "Stormlight"], row.Where.Select(s => s.Name));
        Assert.Equal("1 Chapter, 2 Scenes, 2 Story Texts", row.Contents);
        Assert.Equal(["Chapter", "Scene", "Scene", "Story Text", "Story Text"], row.Items.Select(i => i.TypeName));
        Assert.True(row.CanRestore);
        Assert.Null(row.WhyNot);
    }

    [Fact]
    public async Task A_top_level_item_was_just_in_its_view_and_has_no_contents_line()
    {
        var ada = await Nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        await DeleteAsync(ada);

        var row = Assert.Single((await LogAsync()).Rows);

        Assert.Equal(["Reference Topics"], row.Where.Select(s => s.Name));
        Assert.Null(row.Contents);
        Assert.Empty(row.Items);
    }

    [Fact]
    public async Task An_entry_inside_something_deleted_later_is_blocked_and_names_what_to_restore_first_W10()
    {
        var series = await Nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Saga");
        var book = await Nodes.CreateAsync(series.NodeId, _types["book"], "Book");
        var chapter = await Nodes.CreateAsync(book.NodeId, _types["chapter"], "Opening");
        var scene = await Nodes.CreateAsync(chapter.NodeId, _types["scene"], "Lost scene");
        await DeleteAsync(scene);
        await DeleteAsync(book);

        var log = await LogAsync();

        var blocked = log.Rows.Single(r => r.Action.NodeId == scene.NodeId);
        Assert.False(blocked.CanRestore);
        Assert.Equal("It was inside “Opening”, which is deleted. Restore that first.", blocked.WhyNot);
        Assert.Equal(["Text Library"], blocked.Where.Select(s => s.Name)); // its parent isn't in the live tree
        Assert.True(log.Rows.Single(r => r.Action.NodeId == book.NodeId).CanRestore);
    }

    [Fact]
    public async Task A_restored_entry_is_hidden_unless_asked_for_and_links_to_the_node_F91()
    {
        var ada = await Nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var bob = await Nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Bob");
        await DeleteAsync(ada);
        await DeleteAsync(bob);
        await Nodes.UndeleteAsync(ada.NodeId);

        var log = await LogAsync();

        Assert.Equal(1, log.StillDeleted);
        Assert.Equal(["Bob"], log.Visible(includeRestored: false).Select(r => r.Action.Name));
        Assert.Equal(["Bob", "Ada"], log.Visible(includeRestored: true).Select(r => r.Action.Name));
        var restored = log.Rows.Single(r => r.Action.NodeId == ada.NodeId);
        Assert.False(restored.CanRestore);
        Assert.Null(restored.WhyNot);
        Assert.NotNull(restored.RestoredNode);
        Assert.NotNull(restored.RestoredBy);
    }
}
