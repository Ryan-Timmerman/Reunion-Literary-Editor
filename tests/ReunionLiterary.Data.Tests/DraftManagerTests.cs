using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>F-90: the draft manager's data: the user's own pending drafts, and putting one in place of the saved text.</summary>
public abstract class DraftManagerTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : DraftManagerTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : DraftManagerTests(server);

    private async Task<(ClassicUniverse U, NodeSnapshot Series, NodeSnapshot Outline)> OutlineAsync(string name = "Outline")
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], name);
        return (u, series, outline);
    }

    [Fact]
    public async Task Each_draft_is_listed_with_its_document_owner_and_the_current_revision_F901()
    {
        var (u, series, outline) = await OutlineAsync();
        var current = (await H.Documents.GetAsync(outline.NodeId))!;
        await H.Documents.AutoSaveAsync(current.RevisionId, "<p>One two three</p>");

        var draft = Assert.Single(await H.Documents.GetAutoSavesAsync(u.Id));

        Assert.Equal(outline.NodeId, draft.NodeId);
        Assert.Equal("Outline", draft.Name);
        Assert.False(draft.IsDeleted);
        Assert.Equal(new LibraryOwner(series.NodeId, u.Types["series"], "Stormlight", false), draft.Owner);
        Assert.Equal(current.RevisionId, draft.BaseRevisionId);
        Assert.Equal(current.RevisionId, draft.CurrentRevisionId);
        Assert.False(draft.IsOutdated);
        Assert.Equal(3, draft.WordCount);
        Assert.Equal(H.UserId, draft.CurrentSavedBy);
        Assert.Equal(DateTimeKind.Utc, draft.SavedAt.Kind);
    }

    [Fact]
    public async Task A_draft_is_out_of_date_once_the_document_is_saved_after_it_began_F901()
    {
        var (u, _, outline) = await OutlineAsync();
        var first = (await H.Documents.GetAsync(outline.NodeId))!;
        var newer = await H.Documents.SaveAsync(first.RevisionId, "<p>Saved after</p>");
        H.Tick();
        await H.Documents.AutoSaveAsync(first.RevisionId, "<p>My draft</p>"); // one that began from the revision before

        var draft = Assert.Single(await H.Documents.GetAutoSavesAsync(u.Id));

        Assert.True(draft.IsOutdated);
        Assert.Equal(first.RevisionId, draft.BaseRevisionId);
        Assert.Equal(newer.RevisionId, draft.CurrentRevisionId);
    }

    [Fact]
    public async Task The_draft_of_a_deleted_document_is_still_listed_and_marked_F901()
    {
        var (u, series, outline) = await OutlineAsync();
        await H.Documents.AutoSaveAsync((await H.Documents.GetAsync(outline.NodeId))!.RevisionId, "<p>unsent</p>");
        H.Tick();
        await H.Nodes.DeleteAsync(series.RevisionId);

        var draft = Assert.Single(await H.Documents.GetAutoSavesAsync(u.Id));

        Assert.True(draft.IsDeleted);
        Assert.Equal("Outline", draft.Name);
        Assert.True(draft.Owner!.IsDeleted);
    }

    [Fact]
    public async Task Another_universes_drafts_are_not_listed_and_none_is_an_empty_list_F901()
    {
        var (u, _, outline) = await OutlineAsync();
        var other = await H.CreateClassicAsync("Other");

        Assert.Empty(await H.Documents.GetAutoSavesAsync(u.Id));
        await H.Documents.AutoSaveAsync((await H.Documents.GetAsync(outline.NodeId))!.RevisionId, "<p>x</p>");
        Assert.Empty(await H.Documents.GetAutoSavesAsync(other.Id));
    }

    [Fact]
    public async Task Overwriting_saves_the_draft_as_a_new_revision_and_clears_it_keeping_the_old_text_F903()
    {
        var (u, _, outline) = await OutlineAsync();
        var first = (await H.Documents.GetAsync(outline.NodeId))!;
        var saved = await H.Documents.SaveAsync(first.RevisionId, "<p>Saved text</p>");
        H.Tick();
        await H.Documents.AutoSaveAsync(saved.RevisionId, "<p>Draft text with more words</p>");
        H.Tick();

        var result = await H.Documents.OverwriteWithAutoSaveAsync(outline.NodeId, saved.RevisionId);

        Assert.Equal("Draft text with more words", result.PlainText.Trim());
        Assert.Equal(5, result.WordCount);
        Assert.Equal("Draft text with more words", (await H.Documents.GetAsync(outline.NodeId))!.PlainText.Trim());
        Assert.Null(await H.Documents.GetAutoSaveAsync(outline.NodeId));
        Assert.Empty(await H.Documents.GetAutoSavesAsync(u.Id));
        Assert.Contains("Saved text", (await H.Documents.GetRevisionAsync(saved.RevisionId)).PlainText, StringComparison.Ordinal); // kept in history
        Assert.Equal(3, (await H.Documents.GetRevisionsAsync(outline.NodeId)).Count);
    }

    [Fact]
    public async Task Overwriting_what_someone_saved_since_is_a_conflict_not_a_silent_replace_F903()
    {
        var (_, _, outline) = await OutlineAsync();
        var first = (await H.Documents.GetAsync(outline.NodeId))!;
        await H.Documents.SaveAsync(first.RevisionId, "<p>Saved meanwhile</p>");
        H.Tick();
        await H.Documents.AutoSaveAsync(first.RevisionId, "<p>Draft</p>"); // began from the revision before

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Documents.OverwriteWithAutoSaveAsync(outline.NodeId, first.RevisionId));

        Assert.Equal("Saved meanwhile", (await H.Documents.GetAsync(outline.NodeId))!.PlainText.Trim());
        Assert.NotNull(await H.Documents.GetAutoSaveAsync(outline.NodeId)); // the draft survives a refused overwrite
    }

    [Fact]
    public async Task Overwriting_needs_a_draft_and_a_revision_of_the_same_document_F903()
    {
        var (u, series, outline) = await OutlineAsync();
        var other = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Other");
        var current = (await H.Documents.GetAsync(outline.NodeId))!;

        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Documents.OverwriteWithAutoSaveAsync(outline.NodeId, current.RevisionId)); // no draft

        await H.Documents.AutoSaveAsync(current.RevisionId, "<p>Draft</p>");
        var othersRevision = (await H.Documents.GetAsync(other.NodeId))!.RevisionId;
        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Documents.OverwriteWithAutoSaveAsync(outline.NodeId, othersRevision));
        Assert.Equal("", (await H.Documents.GetAsync(other.NodeId))!.PlainText.Trim()); // nothing was written to the other document
    }

    [Fact]
    public async Task A_draft_of_a_deleted_document_cannot_overwrite_but_can_be_discarded_F903()
    {
        var (u, series, outline) = await OutlineAsync();
        var current = (await H.Documents.GetAsync(outline.NodeId))!;
        await H.Documents.AutoSaveAsync(current.RevisionId, "<p>Draft</p>");
        H.Tick();
        await H.Nodes.DeleteAsync(series.RevisionId);

        await AssertFailsAsync(DataErrorCode.Deleted, () => H.Documents.OverwriteWithAutoSaveAsync(outline.NodeId, current.RevisionId));
        await H.Documents.DiscardAutoSaveAsync(outline.NodeId);

        Assert.Empty(await H.Documents.GetAutoSavesAsync(u.Id));
    }
}

/// <summary>F-90 and W-04.2: drafts are private, so the manager never lists another user's (sharing is PostgreSQL-only).</summary>
public sealed class DraftManagerSharingTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    [Fact]
    public async Task Other_users_drafts_are_never_listed_F901()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        var editor = await H.NewUserAsync("Editor");
        await H.Get<SharingService>().SetGrantAsync(u.Id, GrantAudienceType.User, editor, UniverseRole.Editor);
        await H.Documents.AutoSaveAsync((await H.Documents.GetAsync(outline.NodeId))!.RevisionId, "<p>mine</p>");

        await using var them = H.As(editor);

        Assert.Empty(await them.Get<DocumentService>().GetAutoSavesAsync(u.Id));
        Assert.Single(await H.Documents.GetAutoSavesAsync(u.Id));
    }
}
