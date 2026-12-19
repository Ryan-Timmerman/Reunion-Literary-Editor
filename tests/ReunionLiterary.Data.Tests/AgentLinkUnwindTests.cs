using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;

namespace ReunionLiterary.Data.Tests;

/// <summary>Unwind and purge of the links and version labels agents change (W-14.6, W-14.7).</summary>
public sealed partial class AgentUnwindTests
{
    private sealed record Ages(Guid U, Guid Person, Guid Faction, Guid Other, Guid Member);

    /// <summary>A history universe (timed link types) with a person and two factions.</summary>
    private async Task<Ages> AgesAsync()
    {
        var universe = await H.Universes.CreateAsync("Ages", BuiltInTemplates.History.Structure);
        var rows = await H.Universes.GetStructureRowsAsync(universe.Id);
        Guid Type(string key) => rows.NodeTypes.Single(t => t.Key == key).Id;
        await ApproveAsync(universe.Id);
        var person = await H.Nodes.CreateAsync(universe.RootNodeId, Type("person"), "Ada");
        var faction = await H.Nodes.CreateAsync(universe.RootNodeId, Type("faction"), "Guild");
        var other = await H.Nodes.CreateAsync(universe.RootNodeId, Type("faction"), "Order");
        return new Ages(universe.Id, person.NodeId, faction.NodeId, other.NodeId, rows.ReferenceTypes.Single(t => t.Key == "memberOf").Id);
    }

    private async Task<List<(Guid Target, string Start, string End)>> LinksAsync(Ages a) =>
        [.. (await H.References.GetOfTypeAsync(a.U, a.Member)).Select(r => (r.TargetNodeId, r.Start, r.End)).OrderBy(r => r.Start, StringComparer.Ordinal)];

    [Fact]
    public async Task Unwind_undoes_the_links_an_agent_added_redated_and_removed_W_14_7()
    {
        var a = await AgesAsync();
        var redated = await H.References.AddAsync(a.Person, a.Faction, a.Member, "1840");
        var removed = await H.References.AddAsync(a.Person, a.Other, a.Member, "1850");
        var before = await LinksAsync(a);
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Get<ReferenceService>().UpdatePeriodAsync(redated.Id, "1841", "1842");
            H.Tick();
            await agent.Get<ReferenceService>().RemoveAsync(removed.Id);
            H.Tick();
            var added = await agent.Get<ReferenceService>().AddAsync(a.Person, a.Faction, a.Member, "1900");
            Assert.NotNull(added.AgentTokenId);
        }

        H.Tick();
        var preview = await Unwind.UnwindAsync(a.U, since, preview: true);
        var result = await Unwind.UnwindAsync(a.U, since);

        Assert.Equal((3, 3), (preview.LinksRestored, result.LinksRestored));
        Assert.Equal(before, await LinksAsync(a));
        H.Tick();
        Assert.Equal(0, (await Unwind.UnwindAsync(a.U, since)).LinksRestored);
    }

    [Fact]
    public async Task Unwind_leaves_a_link_a_person_changed_after_the_agent_W_14_7()
    {
        var a = await AgesAsync();
        var link = await H.References.AddAsync(a.Person, a.Faction, a.Member, "1840");
        var since = H.Tick();
        ReferenceSnapshot agents;
        await using (var agent = Agent())
        {
            agents = await agent.Get<ReferenceService>().UpdatePeriodAsync(link.Id, "1841", null);
        }

        H.Tick();
        await H.References.UpdatePeriodAsync(agents.Id, "1841", "1860");
        H.Tick();
        var result = await Unwind.UnwindAsync(a.U, since);

        Assert.Equal(0, result.LinksRestored);
        var skip = Assert.Single(result.Skipped);
        Assert.Equal((a.Person, "Guild"), (skip.NodeId, skip.LinkedName));
        var purged = await Unwind.PurgeAsync(a.U, since);
        Assert.Equal((0, 1), (purged.Links, purged.Skipped));
        Assert.Equal([(a.Faction, "1841", "1860")], await LinksAsync(a));
    }

    [Fact]
    public async Task An_unwind_from_earlier_also_undoes_what_an_earlier_unwind_put_back_W_14_7()
    {
        var a = await AgesAsync();
        var since1 = H.Tick();
        ReferenceSnapshot link;
        await using (var agent = Agent())
        {
            link = await agent.Get<ReferenceService>().AddAsync(a.Person, a.Faction, a.Member, "1840");
        }

        var since2 = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Get<ReferenceService>().RemoveAsync(link.Id);
        }

        H.Tick();
        await Unwind.UnwindAsync(a.U, since2);
        Assert.Single(await LinksAsync(a));
        H.Tick();
        await Unwind.UnwindAsync(a.U, since1);
        Assert.Empty(await LinksAsync(a));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Purge_removes_agents_links_and_never_ends_what_they_changed_W_14_7(bool unwindFirst)
    {
        var a = await AgesAsync();
        var redated = await H.References.AddAsync(a.Person, a.Faction, a.Member, "1840");
        var removed = await H.References.AddAsync(a.Person, a.Other, a.Member, "1850");
        var before = await LinksAsync(a);
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Get<ReferenceService>().UpdatePeriodAsync(redated.Id, "1841", "1842");
            H.Tick();
            await agent.Get<ReferenceService>().RemoveAsync(removed.Id);
            H.Tick();
            // An item the agent made and linked: without its link, nothing keeps it.
            var rows = await agent.Universes.GetStructureRowsAsync(a.U);
            var made = await agent.Nodes.CreateAsync((await H.Universes.GetAsync(a.U)).RootNodeId, rows.NodeTypes.Single(t => t.Key == "faction").Id, "Made");
            await agent.Get<ReferenceService>().AddAsync(a.Person, made.NodeId, a.Member, "1900");
        }

        H.Tick();
        if (unwindFirst)
        {
            await Unwind.UnwindAsync(a.U, since);
            H.Tick();
        }

        var purged = await Unwind.PurgeAsync(a.U, since);

        Assert.Equal((1, 0), (purged.Nodes, purged.Skipped));
        Assert.Equal(before, await LinksAsync(a));
        await using var db = H.OpenAdminDb();
        var stored = await db.NodeReferences.Where(r => r.UniverseId == a.U).ToListAsync();
        Assert.Equal(2, stored.Count);
        Assert.All(stored, r => Assert.True(r.ValidTo is null && r.AgentTokenId is null && r.EndedByAgentTokenId is null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unwind_keeps_an_agent_made_item_a_person_linked_to_W_14_7(bool agentRemovedTheLink)
    {
        var a = await AgesAsync();
        var since = H.Tick();
        Guid made;
        await using (var agent = Agent())
        {
            var rows = await agent.Universes.GetStructureRowsAsync(a.U);
            made = (await agent.Nodes.CreateAsync((await H.Universes.GetAsync(a.U)).RootNodeId, rows.NodeTypes.Single(t => t.Key == "faction").Id, "Made")).NodeId;
        }

        H.Tick();
        var link = await H.References.AddAsync(a.Person, made, a.Member, "1900");
        if (agentRemovedTheLink)
        {
            H.Tick();
            await using var agent = Agent();
            await agent.Get<ReferenceService>().RemoveAsync(link.Id);
        }

        H.Tick();
        var result = await Unwind.UnwindAsync(a.U, since);

        Assert.Equal(0, result.ItemsRemoved);
        var skip = Assert.Single(result.Skipped);
        Assert.Equal((made, UnwindSkipReason.LinkedByAPerson), (skip.NodeId, skip.Reason));
        Assert.Equal([(made, "1900", "")], await LinksAsync(a));
        H.Tick();
        await Unwind.PurgeAsync(a.U, since);
        Assert.Equal([(made, "1900", "")], await LinksAsync(a));
    }

    [Fact]
    public async Task Unwind_does_not_delete_again_an_item_a_person_linked_to_after_an_agent_brought_it_back_W_14_7()
    {
        var a = await AgesAsync();
        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(a.Other))!.RevisionId);
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Nodes.UndeleteAsync(a.Other);
        }

        H.Tick();
        await H.References.AddAsync(a.Person, a.Other, a.Member, "1900");
        H.Tick();
        var result = await Unwind.UnwindAsync(a.U, since);

        Assert.Equal(UnwindSkipReason.LinkedByAPerson, Assert.Single(result.Skipped).Reason);
        Assert.False((await H.Snapshots.GetNodeAsync(a.Other))!.IsDeleted);
    }

    private async Task<(Guid U, Guid Document, Guid Relabelled, Guid Unlabelled)> LabelledAsync()
    {
        var u = await H.CreateClassicAsync();
        await ApproveAsync(u.Id);
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Topic");
        var doc = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "Notes");
        var first = await H.Documents.SaveAsync((await H.Documents.GetAsync(doc.NodeId))!.RevisionId, "<p>One</p>");
        H.Tick();
        var second = await H.Documents.SaveAsync(first.RevisionId, "<p>Two</p>");
        await H.Documents.LabelAsync(first.RevisionId, "Mine 1");
        await H.Documents.LabelAsync(second.RevisionId, "Mine 2");
        return (u.Id, doc.NodeId, first.RevisionId, second.RevisionId);
    }

    private async Task<List<string>> LabelsAsync(Guid document) =>
        [.. (await H.Documents.GetLabelsAsync(document)).Select(l => l.Text).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unwind_and_purge_put_back_the_labels_an_agent_changed_W_14_7(bool unwindFirst)
    {
        var (u, doc, first, second) = await LabelledAsync();
        var since = H.Tick();
        await using (var agent = Agent())
        {
            var label = await agent.Documents.LabelAsync(first, "Agent's");
            Assert.NotNull(label.AgentTokenId);
            H.Tick();
            await agent.Documents.RemoveLabelAsync(second);
        }

        H.Tick();
        if (unwindFirst)
        {
            Assert.Equal(2, (await Unwind.UnwindAsync(u, since)).LabelsRestored);
            Assert.Equal(["Mine 1", "Mine 2"], await LabelsAsync(doc));
            H.Tick();
        }

        var purged = await Unwind.PurgeAsync(u, since);

        Assert.Equal(0, purged.Skipped);
        Assert.Equal(["Mine 1", "Mine 2"], await LabelsAsync(doc));
        await using var db = H.OpenAdminDb();
        Assert.Equal(2, await db.DocumentVersionTags.CountAsync(t => t.UniverseId == u));
    }

    [Fact]
    public async Task Unwind_leaves_a_label_a_person_changed_after_the_agent_and_purge_drops_only_the_agents_W_14_7()
    {
        var (u, doc, first, _) = await LabelledAsync();
        var since = H.Tick();
        await using (var agent = Agent())
        {
            await agent.Documents.LabelAsync(first, "Agent's");
        }

        H.Tick();
        await H.Documents.LabelAsync(first, "Mine again");
        H.Tick();
        var result = await Unwind.UnwindAsync(u, since);

        Assert.Equal(0, result.LabelsRestored);
        Assert.True(Assert.Single(result.Skipped).IsLabel);
        Assert.Equal(1, (await Unwind.PurgeAsync(u, since)).Labels);
        Assert.Equal(["Mine 2", "Mine again"], await LabelsAsync(doc));
    }

    [Fact]
    public async Task An_agents_label_on_its_own_text_does_not_keep_that_text_from_being_purged_W_14_7()
    {
        var (u, doc, _, second) = await LabelledAsync();
        var since = H.Tick();
        await using (var agent = Agent())
        {
            var saved = await agent.Documents.SaveAsync(second, "<p>Agent</p>");
            await agent.Documents.LabelAsync(saved.RevisionId, "Agent's");
        }

        H.Tick();
        var purged = await Unwind.PurgeAsync(u, since);

        Assert.Equal((1, 1, 0), (purged.DocumentRevisions, purged.Labels, purged.Skipped));
        Assert.Equal("<p>Two</p>", (await H.Documents.GetAsync(doc))!.ContentHtml);
    }
}
