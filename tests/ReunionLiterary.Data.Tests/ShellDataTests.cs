using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>What the app shell (Phase 4) needs from the data layer: renaming, preferences, dashboard activity, filters.</summary>
public abstract class ShellDataTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ShellDataTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ShellDataTests(server);

    [Fact]
    public async Task The_root_node_is_not_edited_as_a_node_Q14()
    {
        var u = await H.CreateClassicAsync();
        var root = (await H.Snapshots.GetNodeAsync(u.Root))!;

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.EditAsync(root.RevisionId, new NodeEdit("Renamed", "", Tag.Default)));
        Assert.Equal("Test Universe", (await H.Universes.GetAsync(u.Id)).Name);
    }

    [Fact]
    public async Task Rename_writes_a_new_root_revision_and_keeps_the_tag_Q14()
    {
        var u = await H.CreateClassicAsync();
        var root = (await H.Snapshots.GetNodeAsync(u.Root))!;
        H.Tick();

        var renamed = await H.Universes.RenameAsync(u.Id, root.RevisionId, "  My Saga  ", "A new description");

        Assert.Equal("My Saga", renamed.Name);
        Assert.Equal("A new description", renamed.Description);
        var history = await H.Snapshots.GetHistoryAsync(u.Root);
        Assert.Equal(2, history.Count);
        Assert.Equal(root.Tag, history[1].Tag);
        Assert.Equal(H.Now, history[1].ValidFrom);
    }

    [Fact]
    public async Task Rename_from_an_old_revision_is_a_conflict_W04()
    {
        var u = await H.CreateClassicAsync();
        var root = (await H.Snapshots.GetNodeAsync(u.Root))!;
        await H.Universes.RenameAsync(u.Id, root.RevisionId, "First", "");

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Universes.RenameAsync(u.Id, root.RevisionId, "Second", ""));
    }

    [Fact]
    public async Task Rename_refuses_an_empty_name_or_another_node()
    {
        var u = await H.CreateClassicAsync();
        var root = (await H.Snapshots.GetNodeAsync(u.Root))!;
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        var other = await H.CreateClassicAsync("Other");
        var otherRoot = (await H.Snapshots.GetNodeAsync(other.Root))!;

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Universes.RenameAsync(u.Id, root.RevisionId, "  ", ""));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Universes.RenameAsync(u.Id, person.RevisionId, "Person", ""));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Universes.RenameAsync(u.Id, otherRoot.RevisionId, "Other", ""));
    }

    [Fact]
    public async Task Preferences_are_per_user_and_can_be_set_replaced_and_removed()
    {
        var prefs = H.Get<PreferenceService>();
        Assert.Null(await prefs.GetAsync(PreferenceKeys.LastUniverseId));

        await prefs.SetAsync(PreferenceKeys.LastUniverseId, "one");
        await prefs.SetAsync(PreferenceKeys.LastUniverseId, "two");
        Assert.Equal("two", await prefs.GetAsync(PreferenceKeys.LastUniverseId));

        await using (var db = await H.OpenDbAsync())
        {
            var row = Assert.Single(db.UserPreferences);
            Assert.Equal(H.UserId, row.UserId);
        }

        await prefs.SetAsync(PreferenceKeys.LastUniverseId, null);
        Assert.Null(await prefs.GetAsync(PreferenceKeys.LastUniverseId));
    }

    [Fact]
    public void Book_filter_ids_round_trip_and_skip_garbage()
    {
        Guid[] ids = [Guid.CreateVersion7(), Guid.CreateVersion7()];

        Assert.Equal(ids, PreferenceKeys.ParseIds(PreferenceKeys.FormatIds(ids)));
        Assert.Equal(ids, PreferenceKeys.ParseIds(PreferenceKeys.FormatIds(ids) + ",not-an-id,"));
        Assert.Empty(PreferenceKeys.ParseIds(null));
    }

    [Fact]
    public async Task Activity_counts_manuscript_words_all_words_live_nodes_and_the_latest_change_F06()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"]);
        var kept = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"]);
        var dropped = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"]);
        await WriteStoryAsync(kept.NodeId, "<p>one two three</p>");
        await WriteStoryAsync(dropped.NodeId, "<p>four five</p>");
        var plan = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"]);
        var planRevision = (await H.Documents.GetAsync(plan.NodeId))!.RevisionId;
        await H.Documents.SaveAsync(planRevision, "<p>planning words count too</p>");
        H.Tick();
        var droppedNow = (await H.Snapshots.GetNodeAsync(dropped.NodeId))!;
        await H.Nodes.DeleteAsync(droppedNow.RevisionId);

        var blank = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Blank");

        var activity = await H.Universes.GetActivityAsync([u.Id, blank.Id]);

        Assert.Equal(3, activity[u.Id].ManuscriptWords);
        Assert.Equal(3 + 4, activity[u.Id].TotalWords);
        Assert.Equal(H.Now, activity[u.Id].LastEditedAt);
        var scenes = Assert.Single(activity[u.Id].Types, t => t.NodeTypeId == u.Types["scene"]);
        Assert.Equal(1, scenes.Nodes);
        Assert.Equal(1, Assert.Single(activity[u.Id].Types, t => t.NodeTypeId == u.Types["book"]).Nodes);
        Assert.DoesNotContain(activity[u.Id].Types, t => t.NodeTypeId == u.Types["universe"]);

        // In the order the views show them: the Text Library tree from the top, its document types last.
        Assert.Equal(
            [u.Types["series"], u.Types["book"], u.Types["chapter"], u.Types["scene"], u.Types["planningDocument"], u.Types["storyText"]],
            activity[u.Id].Types.Select(t => t.NodeTypeId));
        Assert.Equal(4, Assert.Single(activity[u.Id].Types, t => t.NodeTypeId == u.Types["planningDocument"]).Words);
        Assert.Equal(0, activity[blank.Id].TotalWords);
        Assert.Equal(blank.CreatedAt, activity[blank.Id].LastEditedAt);
    }

    [Fact]
    public async Task Without_a_story_text_type_there_are_no_manuscript_words_F06()
    {
        var blank = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Blank");
        var structure = await H.Universes.GetStructureRowsAsync(blank.Id);
        var documentType = structure.NodeTypes.Single(t => t.HasDocument);
        var document = await H.Nodes.CreateAsync(blank.RootNodeId, documentType.Id);
        await H.Documents.SaveAsync((await H.Documents.GetAsync(document.NodeId))!.RevisionId, "<p>five words in this document</p>");

        var activity = await H.Universes.GetActivityAsync([blank.Id]);

        Assert.Null(activity[blank.Id].ManuscriptWords);
        Assert.Equal(5, activity[blank.Id].TotalWords);
    }

    [Fact]
    public async Task References_of_one_type_are_listed_for_the_whole_universe_F23()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        var place = await H.Nodes.CreateAsync(u.Root, u.Types["place"]);
        var appears = await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
        var removed = await H.References.AddAsync(place.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
        await H.References.RemoveAsync(removed.Id);

        var live = await H.References.GetOfTypeAsync(u.Id, u.ReferenceTypes["appearsIn"]);

        Assert.Equal([appears.Id], live.Select(r => r.Id));
        Assert.Empty(await H.References.GetOfTypeAsync(u.Id, u.ReferenceTypes["crossReference"]));
    }

    private async Task WriteStoryAsync(Guid sceneId, string html)
    {
        var storyText = Assert.Single(await H.Snapshots.GetChildrenAsync(sceneId));
        var revision = (await H.Documents.GetAsync(storyText.NodeId))!.RevisionId;
        await H.Documents.SaveAsync(revision, html);
    }
}
