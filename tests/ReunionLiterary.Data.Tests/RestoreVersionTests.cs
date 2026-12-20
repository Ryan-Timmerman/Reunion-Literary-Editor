using ReunionLiterary.Core.Search;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>F-47.5, W-10: restoring an earlier version of a document.</summary>
public abstract class RestoreVersionTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : RestoreVersionTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : RestoreVersionTests(server);

    private async Task<(NodeSnapshot Outline, DocumentSnapshot First, DocumentSnapshot Second)> TwoSavesAsync()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        var first = await H.Documents.SaveAsync((await H.Documents.GetAsync(outline.NodeId))!.RevisionId, "<p>One two three</p>");
        H.Tick();
        var second = await H.Documents.SaveAsync(first.RevisionId, "<p>One two three four five</p>");
        H.Tick();
        return (outline, first, second);
    }

    [Fact]
    public async Task Restoring_adds_a_new_revision_with_the_old_text_and_rewrites_nothing_F475()
    {
        var (outline, first, second) = await TwoSavesAsync();

        var restored = await H.Documents.RestoreRevisionAsync(first.RevisionId, second.RevisionId);

        Assert.NotEqual(first.RevisionId, restored.RevisionId); // a new revision, not the old one reopened
        Assert.Equal("One two three", restored.PlainText.Trim());
        Assert.Equal(3, restored.WordCount);
        Assert.Equal(H.UserId, restored.EditedBy);
        Assert.Equal(restored.RevisionId, (await H.Documents.GetAsync(outline.NodeId))!.RevisionId);
        var revisions = await H.Documents.GetRevisionsAsync(outline.NodeId);
        Assert.Equal(4, revisions.Count); // the empty first, two saves, and the restore
        Assert.Equal([0, 3, 5, 3], revisions.Select(r => r.WordCount)); // oldest first
        Assert.Contains("five", (await H.Documents.GetRevisionAsync(second.RevisionId)).PlainText, StringComparison.Ordinal);
        Assert.NotNull((await H.Documents.GetRevisionAsync(second.RevisionId)).ValidTo); // closed, as any replaced revision is
    }

    [Fact]
    public async Task Restoring_is_checked_against_what_the_caller_saw_as_current_F475()
    {
        var (outline, first, second) = await TwoSavesAsync();
        await H.Documents.SaveAsync(second.RevisionId, "<p>Saved after the page was shown</p>");

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Documents.RestoreRevisionAsync(first.RevisionId, second.RevisionId));

        Assert.Equal("Saved after the page was shown", (await H.Documents.GetAsync(outline.NodeId))!.PlainText.Trim());
    }

    [Fact]
    public async Task Restoring_the_version_the_caller_wrongly_thinks_is_current_is_a_conflict_F475()
    {
        var (_, first, _) = await TwoSavesAsync();

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Documents.RestoreRevisionAsync(first.RevisionId, first.RevisionId));
    }

    [Fact]
    public async Task The_current_text_and_text_equal_to_it_cannot_be_restored_F475()
    {
        var (outline, first, second) = await TwoSavesAsync();
        var third = await H.Documents.SaveAsync(second.RevisionId, "<p>One   two  three</p>"); // the first text, reformatted
        H.Tick();

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Documents.RestoreRevisionAsync(third.RevisionId, third.RevisionId));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Documents.RestoreRevisionAsync(first.RevisionId, third.RevisionId));

        Assert.Equal(4, (await H.Documents.GetRevisionsAsync(outline.NodeId)).Count);
    }

    [Fact]
    public async Task A_revision_of_another_document_is_refused_and_nothing_is_written_F475()
    {
        var (outline, _, second) = await TwoSavesAsync();
        var u = await H.Snapshots.GetNodeAsync(outline.ParentNodeId!.Value);
        var other = await H.Nodes.CreateAsync(u!.NodeId, (await H.Snapshots.GetNodeAsync(outline.NodeId))!.NodeTypeId, "Other");
        var othersRevision = (await H.Documents.GetAsync(other.NodeId))!.RevisionId;

        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Documents.RestoreRevisionAsync(othersRevision, second.RevisionId));

        Assert.Equal(3, (await H.Documents.GetRevisionsAsync(outline.NodeId)).Count);
    }

    [Fact]
    public async Task Restoring_keeps_the_users_draft_so_text_typed_meanwhile_is_never_lost_F475()
    {
        var (outline, first, second) = await TwoSavesAsync();
        await H.Documents.AutoSaveAsync(second.RevisionId, "<p>Unsent</p>");
        var before = (await H.Documents.GetAutoSaveAsync(outline.NodeId))!;

        var restored = await H.Documents.RestoreRevisionAsync(first.RevisionId, second.RevisionId);

        var after = await H.Documents.GetAutoSaveAsync(outline.NodeId);
        Assert.NotNull(after);
        Assert.Equal(before.ContentHtml, after.ContentHtml);
        Assert.Equal(before.SavedAt, after.SavedAt);
        Assert.Equal(second.RevisionId, after.BaseDocumentRevisionId); // it still starts from the old revision, so it shows as out of date
        Assert.NotEqual(restored.RevisionId, after.BaseDocumentRevisionId);
    }

    [Fact]
    public async Task A_restored_version_is_found_by_search_like_any_save_F475()
    {
        var (_, first, second) = await TwoSavesAsync();
        await H.Documents.SaveAsync(second.RevisionId, "<p>Entirely different wording</p>");
        var current = (await H.Documents.GetRevisionsAsync(first.NodeId))[^1].RevisionId;

        await H.Documents.RestoreRevisionAsync(first.RevisionId, current);

        var universeId = (await H.Snapshots.GetNodeAsync(first.NodeId))!.UniverseId;

        var results = await H.Search.SearchAsync(new SearchRequest(universeId, "three"));

        Assert.Contains(results.Documents, h => h.NodeId == first.NodeId && h.IsLatest);
    }
}
