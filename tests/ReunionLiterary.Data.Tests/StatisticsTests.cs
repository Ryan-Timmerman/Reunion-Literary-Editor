using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Per-element and universe statistics (F-18.1, F-80): sums of the stored word counts, read as of a time (F-108).</summary>
public abstract class StatisticsTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : StatisticsTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : StatisticsTests(server);

    [Fact]
    public async Task The_universe_adds_up_story_text_plans_and_sections_F80()
    {
        var (u, _, _) = await BuildAsync();

        var stats = (await H.Statistics.GetUniverseAsync(u.Summary.Id)).Statistics;

        Assert.Equal(7, stats.StoryWords);
        Assert.Equal(7 + 3 + 4, stats.TotalWords);
        Assert.Equal(4, stats.TotalDocuments);
        Assert.Equal(
            [("Story text", 7), ("Story plans", 3), ("People", 4)],
            stats.Shares.Select(s => (s.Label, s.Words)));
    }

    [Fact]
    public async Task The_story_tree_rolls_words_up_to_every_level_F80()
    {
        var (u, book, _) = await BuildAsync();

        var stats = (await H.Statistics.GetUniverseAsync(u.Summary.Id)).Statistics;

        var series = Assert.Single(stats.Story);
        Assert.Equal("Saga", series.Name);
        Assert.Equal(7, series.StoryWords);
        Assert.Equal(3, series.PlanWords);
        var theBook = Assert.Single(series.Children);
        Assert.Equal(book, theBook.NodeId);
        Assert.Equal(["Chapter One", "Chapter Two"], theBook.Children.Select(c => c.Name));
        Assert.Equal([5, 2], theBook.Children.Select(c => c.StoryWords));
        Assert.DoesNotContain(stats.Story, n => n.Name == "Ann");
    }

    [Fact]
    public async Task Each_type_has_its_nodes_documents_and_words_F80()
    {
        var (u, _, _) = await BuildAsync();

        var types = (await H.Statistics.GetUniverseAsync(u.Summary.Id)).Statistics.Types.ToDictionary(t => t.Name);

        Assert.Equal(2, types["Chapter"].Nodes);
        Assert.Equal(2, types["Scene"].Nodes);
        Assert.Equal(2, types["Scene"].Documents);
        Assert.Equal(7, types["Scene"].Words);
        Assert.Equal(1, types["Person"].Documents);
        Assert.Equal(4, types["Person"].Words);
        Assert.DoesNotContain("Universe", types.Keys);
    }

    [Fact]
    public async Task One_element_counts_everything_below_it_F18()
    {
        var (u, book, _) = await BuildAsync();

        var element = (await H.Statistics.GetElementAsync(u.Summary.Id, book)).Node;

        Assert.Equal(7, element.StoryWords);
        Assert.Equal(0, element.PlanWords);
        Assert.Equal(2, element.Documents);
    }

    [Fact]
    public async Task Statistics_as_of_a_time_use_the_words_and_nodes_of_that_time_F108()
    {
        var (u, _, scene) = await BuildAsync();
        var before = H.Tick();
        H.Tick();
        var text = (await H.Snapshots.GetChildrenAsync(scene)).Single();
        var document = (await H.Documents.GetAsync(text.NodeId))!;
        await H.Documents.SaveAsync(document.RevisionId, "<p>one two three four five six seven eight nine ten</p>");

        var then = (await H.Statistics.GetUniverseAsync(u.Summary.Id, before)).Statistics;
        var now = (await H.Statistics.GetUniverseAsync(u.Summary.Id)).Statistics;

        Assert.Equal(7, then.StoryWords);
        Assert.Equal(7 - 2 + 10, now.StoryWords);
    }

    [Fact]
    public async Task Assumptions_use_the_settings_and_fall_back_to_the_defaults_A9()
    {
        var u = await H.CreateClassicAsync();
        await H.Settings.SetSettingAsync(u.Summary.Id, "WordsPerPage", "250");

        var assumptions = await H.Statistics.GetAssumptionsAsync(u.Summary.Id);

        Assert.Equal(250, assumptions.WordsPerPage);
        Assert.Equal(357, assumptions.WordsPerMinute);
        Assert.Equal(100_000, assumptions.TypicalBookLength);
    }

    /// <summary>Saga > Book > two chapters (one scene each: 5 and 2 words); a plan under the series (3 words); a person with a plan (4 words).</summary>
    private async Task<(ClassicUniverse U, Guid Book, Guid SecondScene)> BuildAsync()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Saga");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Book");
        var chapter1 = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Chapter One");
        var chapter2 = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Chapter Two");
        var scene1 = await H.Nodes.CreateAsync(chapter1.NodeId, u.Types["scene"], "Opening");
        var scene2 = await H.Nodes.CreateAsync(chapter2.NodeId, u.Types["scene"], "Closing");
        await WriteAsync(scene1.NodeId, "<p>It was a dark night.</p>");
        await WriteAsync(scene2.NodeId, "<p>The end</p>");

        var plan = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        await SaveAsync(plan.NodeId, "<p>Three little words</p>");
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ann");
        var notes = await H.Nodes.CreateAsync(person.NodeId, u.Types["planningDocument"], "Notes");
        await SaveAsync(notes.NodeId, "<p>Tall, quiet and kind</p>");
        return (u, book.NodeId, scene2.NodeId);
    }

    /// <summary>Writes the story text a scene created for itself.</summary>
    private async Task WriteAsync(Guid sceneId, string html) => await SaveAsync((await H.Snapshots.GetChildrenAsync(sceneId)).Single().NodeId, html);

    private async Task SaveAsync(Guid documentNode, string html) =>
        await H.Documents.SaveAsync((await H.Documents.GetAsync(documentNode))!.RevisionId, html);
}
