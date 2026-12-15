using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>F-108.1, F-108.2: the universe at a past time, and the moments worth stepping between.</summary>
public abstract class EditTimelineTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : EditTimelineTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : EditTimelineTests(server);

    [Fact]
    public async Task The_timeline_lists_every_change_once_oldest_first_F1082()
    {
        var u = await H.CreateClassicAsync();
        var created = H.Now;
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ada");
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Notes");
        var document = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Plan");
        var saved = H.Tick();
        var first = await H.Documents.GetAsync(document.NodeId);
        await H.Documents.SaveAsync(first!.RevisionId, "<p>One two three</p>");
        H.Tick();
        var book = await H.Nodes.CreateAsync((await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S")).NodeId, u.Types["book"], "B");
        var reference = await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
        var unlinked = H.Tick();
        await H.References.RemoveAsync(reference.Id);

        var timeline = await H.Snapshots.GetEditTimelineAsync(u.Id);

        Assert.Equal(timeline.Order().Distinct().ToList(), timeline); // sorted, no duplicates
        Assert.Contains(saved, timeline); // a saved document revision
        Assert.Contains(reference.ValidFrom, timeline); // a link added
        Assert.Contains(unlinked, timeline); // a link removed: no revision is written, but the snapshot changes
        Assert.All(timeline, t => Assert.Equal(DateTimeKind.Utc, t.Kind));
        Assert.True(timeline[0] <= created);
    }

    [Fact]
    public async Task Reading_at_a_past_time_shows_what_existed_then_including_what_was_deleted_later_F1081()
    {
        var u = await H.CreateClassicAsync();
        var ada = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ada");
        var empty = await H.Documents.GetAsync(
            (await H.Nodes.CreateAsync((await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Notes")).NodeId, u.Types["planningDocument"], "Plan")).NodeId);
        var before = H.Now;
        H.Tick();
        await H.Documents.SaveAsync(empty!.RevisionId, "<p>One two three</p>");
        H.Tick();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(empty.NodeId))!.RevisionId, "<p>One two three four five six</p>");
        H.Tick();
        var renamed = await H.Nodes.EditAsync(ada.RevisionId, new NodeEdit("Ada Lovelace", ada.Description, ada.Tag));
        var afterRename = H.Now;
        H.Tick();
        await H.Nodes.DeleteAsync(renamed.RevisionId);

        var thenNodes = await H.Snapshots.GetUniverseNodesAsync(u.Id, afterRename);
        var nowNodes = await H.Snapshots.GetUniverseNodesAsync(u.Id);
        var early = await H.Snapshots.GetUniverseNodesAsync(u.Id, before);

        Assert.Contains("Ada Lovelace", thenNodes.Select(n => n.Name));
        Assert.DoesNotContain("Ada Lovelace", nowNodes.Select(n => n.Name)); // deleted later
        Assert.Contains("Ada", early.Select(n => n.Name)); // before the rename
        Assert.Equal(0, (await H.Documents.GetWordCountsAsync(u.Id, before))[empty.NodeId]);
        Assert.Equal(6, (await H.Documents.GetWordCountsAsync(u.Id))[empty.NodeId]);
        Assert.Equal(3, (await H.Documents.GetWordCountsAsync(u.Id, afterRename.AddSeconds(-2)))[empty.NodeId]);
    }

    [Fact]
    public async Task A_universe_with_one_change_has_a_timeline_of_its_creation()
    {
        var u = await H.CreateClassicAsync();

        var timeline = await H.Snapshots.GetEditTimelineAsync(u.Id);

        Assert.NotEmpty(timeline);
        Assert.Equal(u.Summary.CreatedAt, timeline[0]);
    }
}
