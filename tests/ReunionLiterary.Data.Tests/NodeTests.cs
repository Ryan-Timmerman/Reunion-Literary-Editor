using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>A.4 node write rules: create, edit metadata, move / reorder, delete, undelete.</summary>
public abstract class NodeTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : NodeTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : NodeTests(server);

    [Fact]
    public async Task Create_uses_the_default_name_and_tag_and_goes_after_the_last_sibling_A4()
    {
        var u = await H.CreateClassicAsync();
        var first = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var second = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Second");

        Assert.Equal("New Series", first.Name);
        Assert.Equal(Tag.Default, first.Tag);
        Assert.Equal(u.Root, first.ParentNodeId);
        Assert.True(SortKey.Comparer.Compare(first.Sort, second.Sort) < 0);
        Assert.Equal(H.UserId, second.EditedBy);
    }

    [Fact]
    public async Task Creating_a_scene_auto_creates_its_story_text_with_an_empty_document_R08()
    {
        var u = await H.CreateClassicAsync();
        var scene = await CreateSceneAsync(u);

        var children = await H.Snapshots.GetChildrenAsync(scene.NodeId);

        var storyText = Assert.Single(children);
        Assert.Equal(u.Types["storyText"], storyText.NodeTypeId);
        Assert.Equal("Story Text", storyText.Name);
        Assert.Equal(scene.ValidFrom, storyText.ValidFrom);
        var document = await H.Documents.GetAsync(storyText.NodeId);
        Assert.NotNull(document);
        Assert.Equal("", document.ContentHtml);
        Assert.Equal(0, document.WordCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)] // stands for one character too many: InlineData can't build it
    public async Task A_blank_or_over_long_name_is_refused_when_creating_or_renaming_A4(string? name)
    {
        name ??= new string('x', NodeService.MaxNameLength + 1);
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], new string('x', NodeService.MaxNameLength));
        H.Tick();

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.CreateAsync(u.Root, u.Types["series"], name));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(series.RevisionId, new NodeEdit(name, "", series.Tag)));

        Assert.Single(await H.Snapshots.GetChildrenAsync(u.Root), c => c.NodeTypeId == u.Types["series"]);
    }

    [Fact]
    public async Task Create_refuses_a_type_the_parent_does_not_allow()
    {
        var u = await H.CreateClassicAsync();

        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.CreateAsync(u.Root, u.Types["book"]));
    }

    [Fact]
    public async Task Create_refuses_more_than_MaxChildren()
    {
        var u = await H.CreateClassicAsync();
        var scene = await CreateSceneAsync(u);

        await AssertFailsAsync(DataErrorCode.TooManyChildren, () => H.Nodes.CreateAsync(scene.NodeId, u.Types["storyText"]));
    }

    [Fact]
    public async Task Edit_closes_the_old_revision_and_inserts_a_new_one_A4()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        H.Tick();

        var edited = await H.Nodes.EditAsync(created.RevisionId, new NodeEdit("Ada", "A mathematician", new Tag(TagShape.Diamond, 1, 2, 3)));

        Assert.Equal(created.NodeId, edited.NodeId);
        Assert.NotEqual(created.RevisionId, edited.RevisionId);
        Assert.Equal(new Tag(TagShape.Diamond, 1, 2, 3), edited.Tag);
        var history = await H.Snapshots.GetHistoryAsync(created.NodeId);
        Assert.Equal(2, history.Count);
        Assert.Equal(edited.ValidFrom, history[0].ValidTo);
        Assert.Null(history[1].ValidTo);
        Assert.Equal("Ada", history[1].Name);
    }

    [Fact]
    public async Task Edit_from_an_old_revision_is_a_conflict_R04()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        await H.Nodes.EditAsync(created.RevisionId, new NodeEdit("First edit", "", Tag.Default));

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Nodes.EditAsync(created.RevisionId, new NodeEdit("Second edit", "", Tag.Default)));
    }

    [Fact]
    public async Task Revisions_in_one_chain_get_increasing_timestamps_even_if_the_clock_goes_back_A1()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        H.Clock.SetUtcNow(DataHarness.Start.AddHours(-1));

        var edited = await H.Nodes.EditAsync(created.RevisionId, new NodeEdit("Later", "", Tag.Default));

        Assert.Equal(created.ValidFrom.AddTicks(TimeSpan.TicksPerMicrosecond), edited.ValidFrom);
    }

    [Fact]
    public async Task Reorder_writes_one_revision_for_the_moved_node_only_R16()
    {
        var u = await H.CreateClassicAsync();
        var a = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "A");
        var b = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "B");
        var c = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "C");

        await H.Nodes.MoveAsync(c.RevisionId, u.Root, NodePosition.Before(a.NodeId));
        var moved = await H.Nodes.MoveAsync(a.RevisionId, u.Root, NodePosition.After(b.NodeId));

        Assert.Equal(["C", "B", "A"], (await H.Snapshots.GetChildrenAsync(u.Root)).Select(n => n.Name));
        Assert.Single(await H.Snapshots.GetHistoryAsync(b.NodeId));
        Assert.Equal(2, (await H.Snapshots.GetHistoryAsync(a.NodeId)).Count);
        Assert.Equal(u.Root, moved.ParentNodeId);
    }

    [Fact]
    public async Task Move_reparents_under_an_allowed_parent()
    {
        var u = await H.CreateClassicAsync();
        var (book1, chapter) = await CreateChapterAsync(u);
        var book2 = await H.Nodes.CreateAsync(book1.ParentNodeId!.Value, u.Types["book"], "Book 2");

        await H.Nodes.MoveAsync(chapter.RevisionId, book2.NodeId);

        Assert.Empty(await H.Snapshots.GetChildrenAsync(book1.NodeId));
        Assert.Equal(chapter.NodeId, Assert.Single(await H.Snapshots.GetChildrenAsync(book2.NodeId)).NodeId);
    }

    [Fact]
    public async Task Move_refuses_a_parent_whose_type_does_not_allow_the_node()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"]);

        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.MoveAsync(scene.RevisionId, book.NodeId));
    }

    [Fact]
    public async Task Move_refuses_a_cycle_when_the_rules_would_allow_it()
    {
        // A structure where a folder may hold folders, so only the cycle check stops the move.
        var structure = Core.Structures.BuiltInTemplates.Blank.Structure with
        {
            NodeTypes = [.. Core.Structures.BuiltInTemplates.Blank.Structure.NodeTypes, new Core.Structures.NodeTypeDefinition
            {
                Key = "folder", Name = "Folder", PluralName = "Folders", DefaultNewName = "New Folder", ColorHex = "#123456",
            }],
            ChildRules = [.. Core.Structures.BuiltInTemplates.Blank.Structure.ChildRules,
                new Core.Structures.ChildRuleDefinition { ParentKey = "universe", ChildKey = "folder" },
                new Core.Structures.ChildRuleDefinition { ParentKey = "folder", ChildKey = "folder" }],
        };
        var universe = await H.Universes.CreateAsync("Folders", structure);
        var folderType = (await H.Universes.GetStructureRowsAsync(universe.Id)).NodeTypes.Single(t => t.Key == "folder").Id;
        var outer = await H.Nodes.CreateAsync(universe.RootNodeId, folderType);
        var inner = await H.Nodes.CreateAsync(outer.NodeId, folderType);

        await AssertFailsAsync(DataErrorCode.Cycle, () => H.Nodes.MoveAsync(outer.RevisionId, inner.NodeId));
        await AssertFailsAsync(DataErrorCode.Cycle, () => H.Nodes.MoveAsync(outer.RevisionId, outer.NodeId));
    }

    [Fact]
    public async Task Delete_tombstones_the_whole_subtree_at_one_timestamp_A4()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"]);
        H.Tick();

        await H.Nodes.DeleteAsync(book.RevisionId);

        Assert.Empty(await H.Snapshots.GetChildrenAsync(book.ParentNodeId!.Value));
        var log = await H.Snapshots.GetDeleteLogAsync(u.Id);
        Assert.Equal(4, log.Count); // book, chapter, scene, story text
        Assert.Single(log.Select(e => e.DeletedAt).Distinct());
        Assert.All(log, e => Assert.Equal(H.UserId, e.DeletedBy));
        var tombstone = await H.Snapshots.GetNodeAsync(scene.NodeId);
        Assert.NotNull(tombstone);
        Assert.True(tombstone.IsDeleted);
        Assert.Equal(scene.Name, tombstone.Name);
    }

    [Fact]
    public async Task Delete_refuses_to_leave_a_parent_below_MinChildren_A4()
    {
        var u = await H.CreateClassicAsync();
        var scene = await CreateSceneAsync(u);
        var storyText = Assert.Single(await H.Snapshots.GetChildrenAsync(scene.NodeId));

        await AssertFailsAsync(DataErrorCode.TooFewChildren, () => H.Nodes.DeleteAsync(storyText.RevisionId));
    }

    [Fact]
    public async Task Delete_keeps_document_revisions_readable_A4()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"]);
        var document = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"]);
        var empty = await H.Documents.GetAsync(document.NodeId);
        await H.Documents.SaveAsync(empty!.RevisionId, "<p>Keep me</p>");

        await H.Nodes.DeleteAsync(topic.RevisionId);

        Assert.Equal("<p>Keep me</p>", (await H.Documents.GetAsync(document.NodeId))!.ContentHtml);
    }

    [Fact]
    public async Task Undelete_restores_what_was_deleted_together_but_not_earlier_deletes_W10()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        var earlier = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Deleted earlier");
        var later = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Deleted with the book");
        H.Tick();
        await H.Nodes.DeleteAsync(earlier.RevisionId);
        H.Tick();
        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(book.NodeId))!.RevisionId);
        H.Tick();

        var restored = await H.Nodes.UndeleteAsync(book.NodeId);

        Assert.False(restored.IsDeleted);
        var subtree = await H.Snapshots.GetSubtreeAsync(book.NodeId);
        Assert.Equal(["Book", "New Chapter", "Deleted with the book", "Story Text"], subtree.Select(n => n.Node.Name));
        Assert.Contains(later.NodeId, subtree.Select(n => n.Node.NodeId));
    }

    [Fact]
    public async Task Undelete_refuses_while_the_parent_is_deleted()
    {
        var u = await H.CreateClassicAsync();
        var (book, chapter) = await CreateChapterAsync(u);
        H.Tick();
        await H.Nodes.DeleteAsync(book.RevisionId);

        await AssertFailsAsync(DataErrorCode.Deleted, () => H.Nodes.UndeleteAsync(chapter.NodeId));
    }

    [Fact]
    public async Task Edits_to_a_deleted_node_are_refused()
    {
        var u = await H.CreateClassicAsync();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        await H.Nodes.DeleteAsync(person.RevisionId);
        var tombstone = await H.Snapshots.GetNodeAsync(person.NodeId);

        await AssertFailsAsync(DataErrorCode.Deleted, () => H.Nodes.EditAsync(tombstone!.RevisionId, new NodeEdit("x", "", Tag.Default)));
    }

    private async Task<NodeSnapshot> CreateSceneAsync(ClassicUniverse u)
    {
        var (_, chapter) = await CreateChapterAsync(u);
        return await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"]);
    }

    private async Task<(NodeSnapshot Book, NodeSnapshot Chapter)> CreateChapterAsync(ClassicUniverse u)
    {
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Book");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"]);
        return (book, chapter);
    }
}
