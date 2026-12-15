using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>F-92: the historical document library, every document that ever had text, deleted or not.</summary>
public abstract class LibraryTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : LibraryTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : LibraryTests(server);

    [Fact]
    public async Task Every_document_is_listed_with_its_owner_and_revision_count_F921()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var plan = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        await H.Documents.SaveAsync((await H.Documents.GetAsync(plan.NodeId))!.RevisionId, "<p>One two three</p>");
        H.Tick();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(plan.NodeId))!.RevisionId, "<p>One two three four five</p>");
        H.Tick();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Notes");

        var library = await H.Documents.GetLibraryAsync(u.Id);

        var outline = library.Single(d => d.NodeId == plan.NodeId);
        Assert.Equal("Outline", outline.Name);
        Assert.False(outline.IsDeleted);
        Assert.Equal(new LibraryOwner(series.NodeId, u.Types["series"], "Stormlight", false), outline.Owner);
        Assert.Equal(3, outline.Revisions); // the empty one made with the node, and two saves
        Assert.Equal(5, outline.WordCount);
        Assert.True(outline.FirstSaved < outline.LastSaved);
        Assert.Equal(DateTimeKind.Utc, outline.LastSaved.Kind);
        Assert.DoesNotContain(library, d => d.NodeId == series.NodeId); // a node without a document isn't a document
        Assert.DoesNotContain(library, d => d.NodeId == topic.NodeId);
    }

    [Fact]
    public async Task A_deleted_document_stays_with_its_last_name_and_is_marked_F921()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var plan = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        await H.Documents.SaveAsync((await H.Documents.GetAsync(plan.NodeId))!.RevisionId, "<p>Secret plans</p>");
        H.Tick();
        await H.Nodes.DeleteAsync(series.RevisionId);

        var outline = (await H.Documents.GetLibraryAsync(u.Id)).Single(d => d.NodeId == plan.NodeId);

        Assert.True(outline.IsDeleted);
        Assert.Equal("Outline", outline.Name);
        Assert.True(outline.Owner!.IsDeleted); // the owner went with it
        Assert.Equal("Stormlight", outline.Owner.Name);
        Assert.Equal("Secret plans", (await H.Documents.GetRevisionAsync((await H.Documents.GetRevisionsAsync(plan.NodeId))[^1].RevisionId)).PlainText.Trim());
    }

    [Fact]
    public async Task A_rename_shows_the_latest_name_and_a_scenes_story_text_is_owned_by_the_scene_F921()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Notes");
        var plan = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Idea");
        await H.Nodes.EditAsync(plan.RevisionId, new NodeEdit("Better idea", plan.Description, plan.Tag));
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "S");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "B");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "C");
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Opening");

        var library = await H.Documents.GetLibraryAsync(u.Id);

        Assert.Equal("Better idea", library.Single(d => d.NodeId == plan.NodeId).Name);
        var story = library.Single(d => d.Owner?.NodeId == scene.NodeId);
        Assert.Equal(u.Types["storyText"], story.NodeTypeId);
    }

    [Fact]
    public async Task Another_universes_documents_are_not_in_the_library_F921()
    {
        var mine = await H.CreateClassicAsync();
        var other = await H.CreateClassicAsync("Other");
        var series = await H.Nodes.CreateAsync(other.Root, other.Types["series"], "Elsewhere");
        await H.Nodes.CreateAsync(series.NodeId, other.Types["planningDocument"], "Not mine");

        var library = await H.Documents.GetLibraryAsync(mine.Id);

        Assert.DoesNotContain(library, d => d.Name == "Not mine");
    }
}
