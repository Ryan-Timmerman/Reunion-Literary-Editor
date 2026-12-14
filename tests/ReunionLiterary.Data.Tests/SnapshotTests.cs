using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>A.5 snapshot queries: every table resolved at the same time gives a consistent universe (design goal 1).</summary>
public abstract class SnapshotTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : SnapshotTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : SnapshotTests(server);

    [Fact]
    public async Task A_renamed_parent_shows_its_old_name_in_an_old_snapshot_goal1()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Old name");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var before = H.Tick();
        H.Tick();

        await H.Nodes.EditAsync(series.RevisionId, new NodeEdit("New name", "", Tag.Default));

        var old = await H.Snapshots.GetNodeAsync((await H.Snapshots.GetNodeAsync(book.NodeId, before))!.ParentNodeId!.Value, before);
        Assert.Equal("Old name", old!.Name);
        Assert.Equal("New name", (await H.Snapshots.GetNodeAsync(series.NodeId))!.Name);
    }

    [Fact]
    public async Task Subtree_query_returns_depth_first_in_sibling_order_A5()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S");
        var book2 = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "B2");
        var book1 = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "B1", NodePosition.First);
        await H.Nodes.CreateAsync(book1.NodeId, u.Types["chapter"], "C1");
        await H.Nodes.CreateAsync(book2.NodeId, u.Types["chapter"], "C2");

        var tree = await H.Snapshots.GetSubtreeAsync(series.NodeId);

        Assert.Equal(["S", "B1", "C1", "B2", "C2"], tree.Select(t => t.Node.Name));
        Assert.Equal([0, 1, 2, 1, 2], tree.Select(t => t.Depth));
    }

    [Fact]
    public async Task Subtree_as_of_a_time_follows_moves_and_deletes_made_since_A5()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S");
        var book1 = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "B1");
        var book2 = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "B2");
        var chapter = await H.Nodes.CreateAsync(book1.NodeId, u.Types["chapter"], "C");
        var before = H.Tick();
        H.Tick();

        await H.Nodes.MoveAsync(chapter.RevisionId, book2.NodeId);
        await H.Nodes.DeleteAsync(book1.RevisionId);

        Assert.Equal(["S", "B1", "C", "B2"], (await H.Snapshots.GetSubtreeAsync(series.NodeId, before)).Select(t => t.Node.Name));
        Assert.Equal(["S", "B2", "C"], (await H.Snapshots.GetSubtreeAsync(series.NodeId)).Select(t => t.Node.Name));
        Assert.Empty(await H.Snapshots.GetSubtreeAsync(book1.NodeId));
    }

    [Fact]
    public async Task Nothing_exists_before_it_was_created()
    {
        var u = await H.CreateClassicAsync();
        var created = H.Tick();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);

        Assert.Null(await H.Snapshots.GetNodeAsync(person.NodeId, created.AddTicks(-10)));
        Assert.DoesNotContain(person.NodeId, (await H.Snapshots.GetUniverseNodesAsync(u.Id, created.AddTicks(-10))).Select(n => n.NodeId));
        Assert.Contains(person.NodeId, (await H.Snapshots.GetUniverseNodesAsync(u.Id)).Select(n => n.NodeId));
    }

    [Fact]
    public async Task Nodes_of_a_type_are_listed_wherever_they_are()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "On a topic");
        await H.Nodes.CreateAsync(person.NodeId, u.Types["planningDocument"], "On a person");

        var documents = await H.Snapshots.GetNodesOfTypeAsync(u.Id, u.Types["planningDocument"]);

        Assert.Equal(["On a person", "On a topic"], documents.Select(d => d.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Equal_sort_keys_are_ordered_by_node_id_A6()
    {
        var u = await H.CreateClassicAsync();
        var a = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "A");
        var b = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "B");
        await using (var db = await H.OpenDbAsync())
        {
            // As two offline clients could: give both the same key.
            foreach (var r in db.NodeRevisions.Where(r => r.ValidTo == null && (r.NodeId == a.NodeId || r.NodeId == b.NodeId)))
            {
                r.Sort = "a5";
            }

            await db.SaveChangesAsync();
        }

        var children = await H.Snapshots.GetChildrenAsync(u.Root);
        Assert.Equal(new[] { a.NodeId, b.NodeId }.Order(), children.Select(c => c.NodeId));

        // A node placed between them lands exactly there: the tied pair is re-keyed around it (A.6, Phase 4).
        H.Tick();
        var c = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "C", NodePosition.After(children[0].NodeId));
        var after = await H.Snapshots.GetChildrenAsync(u.Root);
        Assert.Equal([children[0].NodeId, c.NodeId, children[1].NodeId], after.Select(n => n.NodeId));
        Assert.Equal(3, after.Select(n => n.Sort).Distinct(StringComparer.Ordinal).Count());
        Assert.All(after, n => Assert.Equal(c.ValidFrom, n.ValidFrom)); // one write, one timestamp (A.1)
    }

    [Fact]
    public async Task A_move_into_a_tied_group_re_keys_only_that_group_A6()
    {
        var u = await H.CreateClassicAsync();
        var first = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "First");
        var tied = new[]
        {
            await H.Nodes.CreateAsync(u.Root, u.Types["series"], "T1"),
            await H.Nodes.CreateAsync(u.Root, u.Types["series"], "T2"),
            await H.Nodes.CreateAsync(u.Root, u.Types["series"], "T3"),
        };
        var last = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Last");
        var mover = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Mover");
        var tiedIds = tied.Select(t => t.NodeId).ToHashSet();
        await using (var db = await H.OpenDbAsync())
        {
            foreach (var r in db.NodeRevisions.Where(r => r.ValidTo == null && tiedIds.Contains(r.NodeId)))
            {
                r.Sort = tied[1].Sort;
            }

            await db.SaveChangesAsync();
        }

        var ordered = (await H.Snapshots.GetChildrenAsync(u.Root)).Select(n => n.NodeId).ToList();
        H.Tick();

        // Before the third of the tied nodes (in NodeId order).
        await H.Nodes.MoveAsync(mover.RevisionId, u.Root, NodePosition.Before(ordered[3]));

        var after = await H.Snapshots.GetChildrenAsync(u.Root);
        Assert.Equal([first.NodeId, ordered[1], ordered[2], mover.NodeId, ordered[3], last.NodeId], after.Select(n => n.NodeId));
        Assert.Equal(after.Count, after.Select(n => n.Sort).Distinct(StringComparer.Ordinal).Count());
        Assert.Single(await H.Snapshots.GetHistoryAsync(first.NodeId)); // outside the group: untouched
        Assert.Single(await H.Snapshots.GetHistoryAsync(last.NodeId));
    }

    [Fact]
    public async Task Placing_next_to_a_tied_group_but_not_inside_it_re_keys_nothing_A6()
    {
        var u = await H.CreateClassicAsync();
        var a = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "A");
        var b = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "B");
        await using (var db = await H.OpenDbAsync())
        {
            foreach (var r in db.NodeRevisions.Where(r => r.ValidTo == null && (r.NodeId == a.NodeId || r.NodeId == b.NodeId)))
            {
                r.Sort = "a5";
            }

            await db.SaveChangesAsync();
        }

        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "At the end");
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "At the start", NodePosition.First);

        Assert.Single(await H.Snapshots.GetHistoryAsync(a.NodeId));
        Assert.Single(await H.Snapshots.GetHistoryAsync(b.NodeId));
    }
}
