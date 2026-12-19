using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Access;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// Unwind and purge (W-14.7) in the cases where the tree, links and later unwinds meet. PostgreSQL only (the server has agents), run as the
/// production role so row-level security applies (A.11).
/// </summary>
public sealed partial class AgentUnwindTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(IServiceCollection services) => services.AddReunionServerAccess();

    private Guid _token;

    private AgentUnwindService Unwind => H.Get<AgentUnwindService>();

    /// <summary>Lets agents into <paramref name="universeId"/> and makes the harness user a token.</summary>
    private async Task ApproveAsync(Guid universeId)
    {
        var adminId = await H.NewUserAsync("Admin");
        await using (var admin = H.As(adminId, isServerAdmin: true))
        {
            await admin.Get<ServerSettingsService>().SetBoolAsync(ServerSettingKeys.AllowAgentAccess, true);
        }

        await H.Get<AgentService>().RequestAsync(universeId);
        await using (var admin = H.As(adminId, isServerAdmin: true))
        {
            await admin.Agents.ApproveAsync(universeId);
        }

        _token = (await H.Get<AgentService>().CreateTokenAsync("My agent", UniverseRole.Editor, TimeSpan.FromDays(30))).Info.Id;
    }

    /// <summary>A universe of folders that nest in each other, so items can move anywhere.</summary>
    private async Task<(Guid U, Guid Root, Guid Folder)> FoldersAsync()
    {
        var structure = BuiltInTemplates.Blank.Structure with
        {
            NodeTypes = [.. BuiltInTemplates.Blank.Structure.NodeTypes, new NodeTypeDefinition
            {
                Key = "folder", Name = "Folder", PluralName = "Folders", DefaultNewName = "New Folder", ColorHex = "#123456",
            }],
            ChildRules = [.. BuiltInTemplates.Blank.Structure.ChildRules,
                new ChildRuleDefinition { ParentKey = "universe", ChildKey = "folder" },
                new ChildRuleDefinition { ParentKey = "folder", ChildKey = "folder" }],
        };
        var universe = await H.Universes.CreateAsync("Folders", structure);
        var folder = (await H.Universes.GetStructureRowsAsync(universe.Id)).NodeTypes.Single(t => t.Key == "folder").Id;
        await ApproveAsync(universe.Id);
        return (universe.Id, universe.RootNodeId, folder);
    }

    private UserScope Agent() => H.AsAgent(H.UserId, _token);

    private async Task<NodeSnapshot> CurrentAsync(Guid nodeId) => (await H.Snapshots.GetNodeAsync(nodeId))!;

    private async Task<List<string>> LiveNamesAsync(Guid root) =>
        [.. (await H.Snapshots.GetSubtreeAsync(root)).Where(t => !t.Node.IsDeleted && t.Node.NodeId != root).Select(t => t.Node.Name)];

    [Fact]
    public async Task Unwind_never_puts_an_item_inside_itself_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var a = await H.Nodes.CreateAsync(root, folder, "A");
        var b = await H.Nodes.CreateAsync(a.NodeId, folder, "B");
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.MoveAsync(b.RevisionId, root);
            H.Tick();
            await agent.Nodes.MoveAsync((await CurrentAsync(a.NodeId)).RevisionId, b.NodeId);
        }

        H.Tick();
        await H.Nodes.EditAsync((await CurrentAsync(a.NodeId)).RevisionId, new NodeEdit("A renamed", "", Tag.Default));
        H.Tick();
        var result = await Unwind.UnwindAsync(u, since);

        Assert.Equal(0, result.ItemsRestored);
        Assert.Contains(result.Skipped, s => s.NodeId == a.NodeId && s.Reason == UnwindSkipReason.ChangedByAPerson);
        Assert.Contains(result.Skipped, s => s.NodeId == b.NodeId && s.Reason == UnwindSkipReason.OldPlaceNoLongerValid);
        Assert.Equal(["B", "A renamed"], await LiveNamesAsync(root)); // both still in the tree, A under B
    }

    [Fact]
    public async Task Unwind_does_not_put_an_item_back_under_a_parent_deleted_since_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var p = await H.Nodes.CreateAsync(root, folder, "P");
        var x = await H.Nodes.CreateAsync(p.NodeId, folder, "X");
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.MoveAsync(x.RevisionId, root);
        }

        H.Tick();
        await H.Nodes.DeleteAsync((await CurrentAsync(p.NodeId)).RevisionId);
        H.Tick();
        var result = await Unwind.UnwindAsync(u, since);

        Assert.Equal(0, result.ItemsRestored);
        var skip = Assert.Single(result.Skipped);
        Assert.Equal((x.NodeId, UnwindSkipReason.OldPlaceNoLongerValid), (skip.NodeId, skip.Reason));
        Assert.Equal(["X"], await LiveNamesAsync(root));
    }

    [Fact]
    public async Task Unwind_keeps_every_agent_made_item_above_something_a_person_added_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var since = H.Tick();
        Guid n, c;
        await using (var agent = Agent())
        {
            n = (await agent.Nodes.CreateAsync(root, folder, "Agent N")).NodeId;
            c = (await agent.Nodes.CreateAsync(n, folder, "Agent C")).NodeId;
        }

        H.Tick();
        await H.Nodes.CreateAsync(c, folder, "My G");
        H.Tick();
        var result = await Unwind.UnwindAsync(u, since);

        Assert.Equal(0, result.ItemsRemoved);
        Assert.Equal(new[] { n, c }.Order(), result.Skipped.Where(s => s.Reason == UnwindSkipReason.HasItemsAddedByAPerson).Select(s => s.NodeId).Order());
        Assert.Equal(["Agent N", "Agent C", "My G"], await LiveNamesAsync(root));
    }

    [Fact]
    public async Task Unwind_removes_an_agent_made_item_once_what_the_agent_moved_into_it_goes_back_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var x = await H.Nodes.CreateAsync(root, folder, "X");
        var since = H.Tick();
        Guid made;
        await using (var agent = Agent())
        {
            made = (await agent.Nodes.CreateAsync(root, folder, "Agent N")).NodeId;
            await agent.Nodes.MoveAsync(x.RevisionId, made);
        }

        H.Tick();
        var result = await Unwind.UnwindAsync(u, since);

        Assert.Equal((1, 1), (result.ItemsRestored, result.ItemsRemoved));
        Assert.Empty(result.Skipped);
        Assert.True((await CurrentAsync(made)).IsDeleted);
        Assert.Equal(["X"], await LiveNamesAsync(root));
    }

    [Fact]
    public async Task A_persons_edit_before_the_agents_neither_blocks_unwind_or_purge_nor_is_lost_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var x = await H.Nodes.CreateAsync(root, folder, "Orig");
        var since = H.Tick();
        await H.Nodes.EditAsync(x.RevisionId, new NodeEdit("Mine", "", Tag.Default));
        H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync((await CurrentAsync(x.NodeId)).RevisionId, new NodeEdit("Agent", "", Tag.Default));
        }

        H.Tick();
        var result = await Unwind.UnwindAsync(u, since, preview: true);
        Assert.Equal(1, result.ItemsRestored);
        Assert.Empty(result.Skipped);

        var purged = await Unwind.PurgeAsync(u, since);
        Assert.Equal((1, 0), (purged.NodeRevisions, purged.Skipped));
        Assert.Equal("Mine", (await CurrentAsync(x.NodeId)).Name);
        Assert.Equal(["Orig", "Mine"], (await H.Snapshots.GetHistoryAsync(x.NodeId)).Select(h => h.Name));
    }

    [Fact]
    public async Task Unwind_puts_back_a_persons_edit_made_before_the_agents_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var x = await H.Nodes.CreateAsync(root, folder, "Orig");
        var since = H.Tick();
        await H.Nodes.EditAsync(x.RevisionId, new NodeEdit("Mine", "", Tag.Default));
        H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync((await CurrentAsync(x.NodeId)).RevisionId, new NodeEdit("Agent", "", Tag.Default));
        }

        H.Tick();
        var result = await Unwind.UnwindAsync(u, since);
        Assert.Equal(1, result.ItemsRestored);
        Assert.Empty(result.Skipped);
        Assert.Equal("Mine", (await CurrentAsync(x.NodeId)).Name);
    }

    [Fact]
    public async Task Unwinding_again_from_an_earlier_time_goes_further_back_and_purge_then_keeps_no_agent_text_W_14_7()
    {
        var u = await H.CreateClassicAsync();
        await ApproveAsync(u.Id);
        var x = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Orig");
        var doc = await H.Nodes.CreateAsync(x.NodeId, u.Types["planningDocument"], "Notes");
        await H.Documents.SaveAsync((await H.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>Mine</p>");
        var since1 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync(x.RevisionId, new NodeEdit("A1", "", Tag.Default));
            await agent.Documents.SaveAsync((await agent.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>A1</p>");
        }

        var since2 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync((await CurrentAsync(x.NodeId)).RevisionId, new NodeEdit("A2", "", Tag.Default));
            await agent.Documents.SaveAsync((await agent.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>A2</p>");
        }

        H.Tick();
        await Unwind.UnwindAsync(u.Id, since2);
        Assert.Equal("A1", (await CurrentAsync(x.NodeId)).Name);
        H.Tick();
        var second = await Unwind.UnwindAsync(u.Id, since1);
        Assert.Equal((1, 1), (second.ItemsRestored, second.DocumentsRestored));
        Assert.Equal("Orig", (await CurrentAsync(x.NodeId)).Name);
        Assert.Equal("<p>Mine</p>", (await H.Documents.GetAsync(doc.NodeId))!.ContentHtml);

        H.Tick();
        await Unwind.PurgeAsync(u.Id, since1);
        Assert.Equal("Orig", (await CurrentAsync(x.NodeId)).Name);
        Assert.DoesNotContain(await H.Snapshots.GetHistoryAsync(x.NodeId), h => h.Name.StartsWith('A'));
        Assert.DoesNotContain(await H.Documents.GetHistoryAsync(doc.NodeId), h => h.ContentHtml.Contains('A', StringComparison.Ordinal));
    }

    [Fact]
    public async Task Purge_after_a_later_unwind_alone_keeps_no_agent_text_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var x = await H.Nodes.CreateAsync(root, folder, "Orig");
        var since1 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync(x.RevisionId, new NodeEdit("A1", "", Tag.Default));
        }

        var since2 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync((await CurrentAsync(x.NodeId)).RevisionId, new NodeEdit("A2", "", Tag.Default));
        }

        H.Tick();
        await Unwind.UnwindAsync(u, since2); // back to A1, by a person's (unwind's) revision
        H.Tick();
        await Unwind.PurgeAsync(u, since1);
        Assert.Equal("Orig", (await CurrentAsync(x.NodeId)).Name);
        Assert.Equal(["Orig"], (await H.Snapshots.GetHistoryAsync(x.NodeId)).Select(h => h.Name));
    }

    [Fact]
    public async Task Purge_keeps_an_unwind_back_to_text_from_before_the_purge_time_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var x = await H.Nodes.CreateAsync(root, folder, "Orig");
        var since1 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync(x.RevisionId, new NodeEdit("A0", "", Tag.Default));
        }

        var since2 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync((await CurrentAsync(x.NodeId)).RevisionId, new NodeEdit("A1", "", Tag.Default));
        }

        H.Tick();
        await Unwind.UnwindAsync(u, since1); // back to Orig
        H.Tick();
        await Unwind.PurgeAsync(u, since2); // only A1 goes; the unwind to Orig stays
        Assert.Equal("Orig", (await CurrentAsync(x.NodeId)).Name);
        Assert.Equal(["Orig", "A0", "Orig"], (await H.Snapshots.GetHistoryAsync(x.NodeId)).Select(h => h.Name));
    }

    [Fact]
    public async Task Purge_moves_a_draft_on_the_agents_text_back_to_the_persons_text_before_it_W_14_7()
    {
        var u = await H.CreateClassicAsync();
        await ApproveAsync(u.Id);
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var doc = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Notes");
        var since = H.Tick();
        var mine = await H.Documents.SaveAsync((await H.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>Mine</p>");
        H.Tick();
        DocumentSnapshot agents;
        await using (var agent = Agent())
        {
            agents = await agent.Documents.SaveAsync(mine.RevisionId, "<p>Agent</p>");
        }

        H.Tick();
        Assert.True(await H.Documents.AutoSaveAsync(agents.RevisionId, "<p>Agent and my draft</p>"));
        H.Tick();
        var purged = await Unwind.PurgeAsync(u.Id, since);

        Assert.Equal((1, 0), (purged.DocumentRevisions, purged.Skipped));
        Assert.Equal("<p>Mine</p>", (await H.Documents.GetAsync(doc.NodeId))!.ContentHtml);
        Assert.Equal(mine.RevisionId, (await H.Documents.GetAutoSaveAsync(doc.NodeId))!.BaseDocumentRevisionId);
    }

    [Fact]
    public async Task Unwind_leaves_the_document_of_an_agent_made_item_it_keeps_for_a_person_W_14_7()
    {
        var u = await H.CreateClassicAsync();
        await ApproveAsync(u.Id);
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var since = H.Tick();
        Guid doc;
        await using (var agent = Agent())
        {
            doc = (await agent.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Agent notes")).NodeId;
            await agent.Documents.SaveAsync((await agent.Documents.GetAsync(doc))!.RevisionId, "<p>Agent text</p>");
        }

        H.Tick();
        await H.Nodes.EditAsync((await CurrentAsync(doc)).RevisionId, new NodeEdit("My notes", "", Tag.Default));
        H.Tick();
        var result = await Unwind.UnwindAsync(u.Id, since);

        Assert.Equal(0, result.DocumentsRestored);
        Assert.Equal(doc, Assert.Single(result.Skipped).NodeId);
        Assert.Equal("<p>Agent text</p>", (await H.Documents.GetAsync(doc))!.ContentHtml);
    }

    [Fact]
    public async Task Unwinding_an_agents_delete_brings_its_links_back_and_purge_leaves_them_never_ended_W_14_7()
    {
        var u = await H.CreateClassicAsync();
        await ApproveAsync(u.Id);
        var appearsIn = u.ReferenceTypes["appearsIn"];
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var other = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        await H.References.AddAsync(person.NodeId, book.NodeId, appearsIn);
        await H.References.AddAsync(person.NodeId, other.NodeId, appearsIn);
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.DeleteAsync(book.RevisionId);
            await agent.Nodes.DeleteAsync(other.RevisionId);
        }

        H.Tick();
        await Unwind.UnwindAsync(u.Id, since, UnwindScope.Everything);
        Assert.Equal(2, (await H.References.GetOfTypeAsync(u.Id, appearsIn)).Count);

        // A purge without an unwind first also brings the agent-deleted item back with its links.
        var lone = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        await H.References.AddAsync(person.NodeId, lone.NodeId, appearsIn);
        H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.DeleteAsync(lone.RevisionId);
        }

        H.Tick();
        await Unwind.PurgeAsync(u.Id, since);
        Assert.False((await CurrentAsync(lone.NodeId)).IsDeleted);
        Assert.Equal(3, (await H.References.GetOfTypeAsync(u.Id, appearsIn)).Count);

        await using var db = H.OpenAdminDb();
        var rows = await db.NodeReferences.Where(r => r.UniverseId == u.Id).ToListAsync();
        Assert.Equal(3, rows.Count); // one lifetime each: none ended by the agent's delete, none reopened by the unwind
        Assert.All(rows, r => Assert.Null(r.ValidTo));
    }

    [Fact]
    public async Task Unwind_and_purge_refuse_a_protected_universe_unless_it_is_unlocked_F_05_W_14_7()
    {
        var (u, root, folder) = await FoldersAsync();
        var x = await H.Nodes.CreateAsync(root, folder, "Orig");
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.EditAsync(x.RevisionId, new NodeEdit("Agent", "", Tag.Default));
        }

        await H.Get<SettingsService>().SetSettingAsync(u, UniverseSettingKeys.IsProtected, "true");
        H.Tick();
        var refused = await Assert.ThrowsAsync<DataException>(() => Unwind.UnwindAsync(u, since));
        Assert.Equal(DataErrorCode.Invalid, refused.Code);
        await Assert.ThrowsAsync<DataException>(() => Unwind.PurgeAsync(u, since));
        Assert.Equal("Agent", (await CurrentAsync(x.NodeId)).Name);

        await Unwind.UnwindAsync(u, since, protectionUnlocked: true);
        Assert.Equal("Orig", (await CurrentAsync(x.NodeId)).Name);
        await Unwind.PurgeAsync(u, since, protectionUnlocked: true);
    }
}
