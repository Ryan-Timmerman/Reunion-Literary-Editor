using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>An agent acts as its user, but never touches that user's drafts (W-14.5: agents have no autosave drafts).</summary>
public abstract class AgentDraftTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : AgentDraftTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : AgentDraftTests(server);

    [Fact]
    public async Task An_agents_save_keeps_its_users_unsaved_draft_W_14_5()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var notes = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Notes");
        var empty = (await H.Documents.GetAsync(notes.NodeId))!;
        Assert.True(await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>My unsaved chapter</p>"));

        H.Tick();
        await using (var agent = H.AsAgent(H.UserId, Guid.CreateVersion7()))
        {
            await agent.Documents.SaveAsync(empty.RevisionId, "<p>Agent text</p>");
        }

        var draft = await H.Documents.GetAutoSaveAsync(notes.NodeId);
        Assert.NotNull(draft);
        Assert.Equal("<p>My unsaved chapter</p>", draft.ContentHtml);
    }

    [Fact]
    public async Task A_persons_save_still_deletes_their_draft_A_4()
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var notes = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Notes");
        var empty = (await H.Documents.GetAsync(notes.NodeId))!;
        Assert.True(await H.Documents.AutoSaveAsync(empty.RevisionId, "<p>Draft</p>"));

        H.Tick();
        await H.Documents.SaveAsync(empty.RevisionId, "<p>Saved</p>");

        Assert.Null(await H.Documents.GetAutoSaveAsync(notes.NodeId));
    }
}
