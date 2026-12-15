using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Daily counts read from a real history (F-81, F-18.2): one row per day with edits, counted as the universe stood after the day's last change.</summary>
public abstract class DailyCountsTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : DailyCountsTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : DailyCountsTests(server);

    [Fact]
    public async Task Each_day_with_edits_has_a_row_counted_after_its_last_change_F81()
    {
        var u = await H.CreateClassicAsync();
        var book = await H.Nodes.CreateAsync((await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S")).NodeId, u.Types["book"], "B");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "C1");
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Sc");
        await WriteAsync(scene.NodeId, "<p>one two three</p>");
        H.Clock.Advance(TimeSpan.FromDays(2));
        await WriteAsync(scene.NodeId, "<p>one two three four five</p>");
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ann");

        var table = await H.DailyCounts.GetUniverseAsync(u.Summary.Id, TimeZoneInfo.Utc);

        Assert.Equal(2, table.Rows.Count);
        var story = table.Columns.ToList().IndexOf("Story words");
        var people = table.Columns.ToList().IndexOf("People");
        Assert.Equal([3, 5], table.Rows.Select(r => r.Values[story]));
        Assert.Equal([0, 1], table.Rows.Select(r => r.Values[people]));
        Assert.StartsWith("Date,Story words,", table.ToCsv());
    }

    [Fact]
    public async Task An_element_counts_story_words_per_child_chapter_F18_2()
    {
        var u = await H.CreateClassicAsync();
        var book = await H.Nodes.CreateAsync((await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S")).NodeId, u.Types["book"], "B");
        var c1 = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "First");
        var c2 = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Second");
        await WriteAsync((await H.Nodes.CreateAsync(c1.NodeId, u.Types["scene"], "a")).NodeId, "<p>one two</p>");
        await WriteAsync((await H.Nodes.CreateAsync(c2.NodeId, u.Types["scene"], "b")).NodeId, "<p>one two three four</p>");

        var table = await H.DailyCounts.GetElementAsync(u.Summary.Id, book.NodeId, TimeZoneInfo.Utc);

        Assert.Equal(["First", "Second", "Documents of its own", "Total story words"], table.Columns);
        Assert.Equal([2, 4, 0, 6], Assert.Single(table.Rows).Values);
    }

    [Fact]
    public async Task Counts_as_of_a_past_time_leave_out_later_edits_and_names_F108()
    {
        var u = await H.CreateClassicAsync();
        var book = await H.Nodes.CreateAsync((await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S")).NodeId, u.Types["book"], "B");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Before");
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Sc");
        await WriteAsync(scene.NodeId, "<p>one two three</p>");
        H.Clock.Advance(TimeSpan.FromDays(1));
        var at = H.Clock.GetUtcNow().UtcDateTime;
        H.Clock.Advance(TimeSpan.FromDays(1));
        await WriteAsync(scene.NodeId, "<p>one two three four five</p>");
        await H.Nodes.EditAsync(chapter.RevisionId, new NodeEdit("After", "", chapter.Tag));

        var universe = await H.DailyCounts.GetUniverseAsync(u.Summary.Id, TimeZoneInfo.Utc, at);
        var element = await H.DailyCounts.GetElementAsync(u.Summary.Id, book.NodeId, TimeZoneInfo.Utc, at);

        Assert.Equal(3, Assert.Single(universe.Rows).Values[0]);
        Assert.Equal("Before", element.Columns[0]);
        Assert.Equal([3, 0, 3], Assert.Single(element.Rows).Values);
    }

    [Fact]
    public async Task A_document_node_is_not_an_element_and_a_missing_one_is_not_found()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"]);
        var document = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"]);

        await AssertFailsAsync(DataErrorCode.NotFound, () => H.DailyCounts.GetElementAsync(u.Summary.Id, document.NodeId, TimeZoneInfo.Utc));
        await AssertFailsAsync(DataErrorCode.NotFound, () => H.DailyCounts.GetElementAsync(u.Summary.Id, Guid.CreateVersion7(), TimeZoneInfo.Utc));
    }

    private async Task WriteAsync(Guid sceneId, string html)
    {
        var text = (await H.Snapshots.GetChildrenAsync(sceneId)).Single();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(text.NodeId))!.RevisionId, html);
    }
}
