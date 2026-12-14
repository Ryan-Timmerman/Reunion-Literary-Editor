using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>A.4 "Save document", "Autosave", "Label a revision"; R-13 word counts.</summary>
public abstract class DocumentTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : DocumentTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : DocumentTests(server);

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IHtmlCleaner, ScriptStrippingCleaner>();

    [Fact]
    public async Task Drafts_are_cleaned_like_saves_A2()
    {
        var (node, empty) = await CreateDocumentAsync();

        await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>Two words</p><script>alert('x') one two three</script>");

        var draft = await H.Documents.GetAutoSaveAsync(node);
        Assert.Equal("<p>Two words</p>", draft!.ContentHtml);
        Assert.Equal(2, draft.WordCount);
    }

    /// <summary>A stand-in for the Phase 3 sanitizer that only removes script elements.</summary>
    private sealed class ScriptStrippingCleaner : IHtmlCleaner
    {
        public string Clean(string html) =>
            System.Text.RegularExpressions.Regex.Replace(html, "<script.*?</script>", "", System.Text.RegularExpressions.RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Save_stores_plain_text_and_word_count_computed_in_CSharp_R13()
    {
        var (_, empty) = await CreateDocumentAsync();

        var saved = await H.Documents.SaveAsync(empty.RevisionId, "<p>It was a <b>dark</b> night.</p><p>The end</p>");

        Assert.Equal(7, saved.WordCount);
        Assert.Equal("It was a dark night.\nThe end", saved.PlainText);
        Assert.Equal(H.UserId, saved.EditedBy);
    }

    [Fact]
    public async Task Save_closes_the_previous_revision_and_keeps_history_F47()
    {
        var (node, empty) = await CreateDocumentAsync();
        H.Tick();
        var first = await H.Documents.SaveAsync(empty.RevisionId, "<p>one</p>");
        H.Tick();
        var second = await H.Documents.SaveAsync(first.RevisionId, "<p>one two</p>");

        var history = await H.Documents.GetHistoryAsync(node);

        Assert.Equal([0, 1, 2], history.Select(r => r.WordCount));
        Assert.Equal(first.ValidFrom, history[0].ValidTo);
        Assert.Equal(second.ValidFrom, history[1].ValidTo);
        Assert.Null(history[2].ValidTo);
    }

    [Fact]
    public async Task Save_from_an_old_revision_is_a_conflict_R04()
    {
        var (_, empty) = await CreateDocumentAsync();
        await H.Documents.SaveAsync(empty.RevisionId, "<p>mine</p>");

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Documents.SaveAsync(empty.RevisionId, "<p>theirs</p>"));
    }

    [Fact]
    public async Task Autosave_keeps_one_draft_per_user_and_saving_removes_it_F44()
    {
        var (node, empty) = await CreateDocumentAsync();

        Assert.True(await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>draft one</p>"));
        Assert.False(await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>draft one</p>"));
        Assert.True(await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>draft two words</p>"));

        var draft = await H.Documents.GetAutoSaveAsync(node);
        Assert.NotNull(draft);
        Assert.Equal("<p>draft two words</p>", draft.ContentHtml);
        Assert.Equal(3, draft.WordCount);
        Assert.Equal(empty.RevisionId, draft.BaseDocumentRevisionId);
        Assert.Single(await H.Documents.GetHistoryAsync(node));

        await H.Documents.SaveAsync(empty.RevisionId, draft.ContentHtml);
        Assert.Null(await H.Documents.GetAutoSaveAsync(node));
    }

    [Fact]
    public async Task A_discarded_draft_is_gone()
    {
        var (node, empty) = await CreateDocumentAsync();
        await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>draft</p>");

        await H.Documents.DiscardAutoSaveAsync(node);

        Assert.Null(await H.Documents.GetAutoSaveAsync(node));
    }

    [Fact]
    public async Task Relabeling_closes_the_old_label_and_removing_closes_it_F47()
    {
        var (node, empty) = await CreateDocumentAsync();
        var saved = await H.Documents.SaveAsync(empty.RevisionId, "<p>text</p>");
        await H.Documents.LabelAsync(saved.RevisionId, "First draft");
        var beforeRelabel = H.Tick();
        H.Tick();
        await H.Documents.LabelAsync(saved.RevisionId, "Sent to editor");

        Assert.Equal("First draft", Assert.Single(await H.Documents.GetLabelsAsync(node, beforeRelabel)).Text);
        Assert.Equal("Sent to editor", Assert.Single(await H.Documents.GetLabelsAsync(node)).Text);

        await H.Documents.RemoveLabelAsync(saved.RevisionId);
        Assert.Empty(await H.Documents.GetLabelsAsync(node));
    }

    [Fact]
    public async Task Saving_the_document_of_a_deleted_node_is_refused()
    {
        var (node, empty) = await CreateDocumentAsync();
        var revision = await H.Snapshots.GetNodeAsync(node);
        await H.Nodes.DeleteAsync(revision!.RevisionId);

        await AssertFailsAsync(DataErrorCode.Deleted, () => H.Documents.SaveAsync(empty.RevisionId, "<p>late</p>"));
    }

    [Fact]
    public async Task Document_as_of_a_time_returns_the_revision_valid_then_F108()
    {
        var (node, empty) = await CreateDocumentAsync();
        H.Tick();
        await H.Documents.SaveAsync(empty.RevisionId, "<p>old</p>");
        var between = H.Tick();
        var current = await H.Documents.GetAsync(node);
        H.Tick();
        await H.Documents.SaveAsync(current!.RevisionId, "<p>new</p>");

        Assert.Equal("<p>old</p>", (await H.Documents.GetAsync(node, between))!.ContentHtml);
        Assert.Equal("<p>new</p>", (await H.Documents.GetAsync(node))!.ContentHtml);
        Assert.Null(await H.Documents.GetAsync(node, DataHarness.Start.UtcDateTime.AddDays(-1)));
    }

    [Fact]
    public async Task The_revision_list_has_no_content_and_a_revision_is_read_on_its_own_F47_1()
    {
        var (node, empty) = await CreateDocumentAsync();
        H.Tick();
        var first = await H.Documents.SaveAsync(empty.RevisionId, "<p>one two</p>");
        H.Tick();
        var second = await H.Documents.SaveAsync(first.RevisionId, "<p>one two three</p>");

        var revisions = await H.Documents.GetRevisionsAsync(node);

        Assert.Equal([empty.RevisionId, first.RevisionId, second.RevisionId], revisions.Select(r => r.RevisionId));
        Assert.Equal([0, 2, 3], revisions.Select(r => r.WordCount));
        Assert.Equal(first.ValidFrom, revisions[0].ValidTo);
        Assert.Null(revisions[2].ValidTo);
        Assert.Equal(H.UserId, revisions[2].EditedBy);

        var old = await H.Documents.GetRevisionAsync(first.RevisionId);
        Assert.Equal("<p>one two</p>", old.ContentHtml);
        Assert.Equal("one two", old.PlainText);
        Assert.NotNull(old.ValidTo);
    }

    [Fact]
    public async Task Reading_a_revision_that_doesnt_exist_is_not_found()
    {
        await CreateDocumentAsync();

        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Documents.GetRevisionAsync(Guid.CreateVersion7()));
    }

    [Fact]
    public async Task A_document_longer_than_the_limit_is_refused_by_saves_and_drafts()
    {
        var (node, empty) = await CreateDocumentAsync();
        var tooLong = "<p>" + new string('a', DocumentMetrics.MaxHtmlLength) + "</p>";

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Documents.SaveAsync(empty.RevisionId, tooLong));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Documents.AutoSaveAsync(empty.RevisionId, tooLong));
        Assert.Equal(empty.RevisionId, (await H.Documents.GetAsync(node))!.RevisionId);
    }

    private async Task<(Guid Node, DocumentSnapshot Empty)> CreateDocumentAsync()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"]);
        var document = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"]);
        return (document.NodeId, (await H.Documents.GetAsync(document.NodeId))!);
    }
}
