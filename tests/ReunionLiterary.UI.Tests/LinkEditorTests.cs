using Bunit;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>Links that read the same from both ends and links that last for a period, on a node's page (F-24).</summary>
public sealed class LinkEditorTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();

    public LinkEditorTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync() => await Services.GetRequiredService<AppStartup>().EnsureStartedAsync();

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    [Fact]
    public async Task A_marriage_is_added_with_dates_shows_on_both_spouses_and_its_dates_can_be_changed()
    {
        var template = await Services.GetRequiredService<TemplateService>()
            .CreateAsync("Family", "", FamilyTreeStructureTests.BuildFamilyStructure().ToStructure());
        var references = Services.GetRequiredService<ReferenceService>();
        var universes = Services.GetRequiredService<UniverseService>();
        var universe = await universes.CreateFromTemplateAsync(template.Id, "Family");
        var rows = await universes.GetStructureRowsAsync(universe.Id);
        var person = rows.NodeTypes.Single(t => t.Key == "person").Id;
        var nodes = Services.GetRequiredService<NodeService>();
        var line = await nodes.CreateAsync(universe.RootNodeId, rows.NodeTypes.Single(t => t.Key == "familyLine").Id, "Line");
        var ann = await nodes.CreateAsync(line.NodeId, person, "Ann");
        var bob = await nodes.CreateAsync(line.NodeId, person, "Bob");
        var model = await Services.GetRequiredService<UniverseLoader>().LoadAsync(universe.Id);
        var kind = model.LinkKinds(model.Node(ann.NodeId)!).Single(k => k.ReferenceType.Key == "spouse");

        var page = Render<LinkEditor>(p => p.Add(c => c.Model, model).Add(c => c.Node, model.Node(ann.NodeId)!).Add(c => c.Kind, kind));
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll("[data-add]")));
        // The list of people to add can be searched by name.
        page.Find("input[aria-label='Search the list']").Input("bo");
        Assert.Single(page.FindAll("[data-add]"));
        page.Find("input[aria-label='Search the list']").Input("");
        page.Find("button[aria-label='Edit New start']").Click();
        page.Find("input[aria-label='New start year']").Change("1957");
        Assert.True(page.Find("select[aria-label='New start day']").HasAttribute("disabled")); // waits for a month
        page.Find("select[aria-label='New start month']").Change("6");
        page.Find("select[aria-label='New start day']").Change("12");
        page.Find("input[aria-label='New start time']").Change("14:30");
        page.Find("[data-add='Bob'] button").Click();

        page.WaitForAssertion(() => Assert.Equal("1957-06-12T14:30", page.Find("[data-link='Bob'] [data-date='Start'] .rl-date-text").TextContent));
        Assert.Equal("1957-06-12T14:30", (await OnlyLinkAsync(references, ann.NodeId)).Start);
        // A timed pair can be linked again, so Bob is still offered.
        Assert.NotEmpty(page.FindAll("[data-add='Bob']"));

        Assert.Equal("not set", page.Find("[data-link='Bob'] [data-date='End'] .rl-date-text").TextContent); // read-only until the pencil is used
        Assert.Empty(page.FindAll("[data-link='Bob'] input[aria-label='End year']"));
        page.Find("[data-link='Bob'] button[aria-label='Edit End']").Click();
        page.Find("[data-link='Bob'] input[aria-label='End year']").Change("1980");
        page.FindAll("button").Single(b => b.TextContent.Contains("Save dates", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Equal("1980", Assert.Single(references.GetOutgoingAsync(ann.NodeId).Result.Concat(references.GetIncomingAsync(ann.NodeId).Result)).End));

        // Seen from Bob, the same single link, with the other end being Ann.
        var bobKind = model.LinkKinds(model.Node(bob.NodeId)!).Single(k => k.ReferenceType.Key == "spouse");
        var bobPage = Render<LinkEditor>(p => p.Add(c => c.Model, model).Add(c => c.Node, model.Node(bob.NodeId)!).Add(c => c.Kind, bobKind));
        bobPage.WaitForAssertion(() => Assert.Equal("1980", bobPage.Find("[data-link='Ann'] [data-date='End'] .rl-date-text").TextContent));

        // A period that ends before it starts is explained, not lost.
        page.Find("[data-link='Bob'] button[aria-label='Edit Start']").Click();
        page.Find("[data-link='Bob'] input[aria-label='Start year']").Change("1990");
        page.FindAll("button").Single(b => b.TextContent.Contains("Save dates", StringComparison.Ordinal)).Click();
        page.WaitForAssertion(() => Assert.Contains("start after it ends", page.Find(".rl-error").TextContent, StringComparison.Ordinal));

        // One click makes the end the same as the start.
        page.Find("[data-link='Bob'] .rl-same-date").Click();
        Assert.Equal("1990", page.Find("[data-link='Bob'] input[aria-label='End year']").GetAttribute("value"));
        Assert.Empty(page.FindAll("[data-link='Bob'] .rl-same-date"));
    }

    [Fact]
    public async Task A_links_plain_list_shows_each_link_and_its_dates_with_nothing_to_expand_F24()
    {
        var template = await Services.GetRequiredService<TemplateService>()
            .CreateAsync("Family", "", FamilyTreeStructureTests.BuildFamilyStructure().ToStructure());
        var references = Services.GetRequiredService<ReferenceService>();
        var universes = Services.GetRequiredService<UniverseService>();
        var universe = await universes.CreateFromTemplateAsync(template.Id, "Family");
        var rows = await universes.GetStructureRowsAsync(universe.Id);
        var person = rows.NodeTypes.Single(t => t.Key == "person").Id;
        var nodes = Services.GetRequiredService<NodeService>();
        var line = await nodes.CreateAsync(universe.RootNodeId, rows.NodeTypes.Single(t => t.Key == "familyLine").Id, "Line");
        var ann = await nodes.CreateAsync(line.NodeId, person, "Ann");
        var bob = await nodes.CreateAsync(line.NodeId, person, "Bob");
        var cy = await nodes.CreateAsync(line.NodeId, person, "Cy");
        var spouse = rows.ReferenceTypes.Single(t => t.Key == "spouse").Id;
        await references.AddAsync(ann.NodeId, bob.NodeId, spouse, "1957-06", "1980");
        await references.AddAsync(ann.NodeId, cy.NodeId, spouse, "1990", "");
        var model = await Services.GetRequiredService<UniverseLoader>().LoadAsync(universe.Id);
        var kind = model.LinkKinds(model.Node(ann.NodeId)!).Single(k => k.ReferenceType.Key == "spouse");

        string? summary = null;
        var page = Render<LinkList>(p => p.Add(c => c.Model, model).Add(c => c.Node, model.Node(ann.NodeId)!).Add(c => c.Kind, kind)
            .Add(c => c.SummaryChanged, s => summary = s));

        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".rl-link-item").Count));
        Assert.Contains("1957-06 – 1980", page.Find("[data-link='Bob']").TextContent, StringComparison.Ordinal);
        Assert.Contains("from 1990", page.Find("[data-link='Cy']").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("button"));
        Assert.Empty(page.FindAll("input"));
        Assert.Equal("2 People", summary); // what the section heading shows when it is collapsed

        // Collapsed (the heading's toggle, in SidePanel), the list is not drawn but still reports its summary.
        page.Render(p => p.Add(c => c.Open, false));
        Assert.Empty(page.FindAll(".rl-link-item"));
    }

    private static async Task<ReferenceSnapshot> OnlyLinkAsync(ReferenceService references, Guid nodeId) =>
        Assert.Single([.. await references.GetOutgoingAsync(nodeId), .. await references.GetIncomingAsync(nodeId)]);
}
