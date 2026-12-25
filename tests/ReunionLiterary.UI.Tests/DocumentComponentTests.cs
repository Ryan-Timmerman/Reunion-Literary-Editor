using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Radzen;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Components;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>
/// The Phase 5 components with bUnit, on a real local database: Quick add and Quick open (F-25, F-48), the references
/// panel with Auto and backlinks (F-50 to F-53), and the history page with version labels (F-47).
/// </summary>
public sealed class DocumentComponentTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;
    private NodeSnapshot _series = default!, _outline = default!, _person = default!;

    public DocumentComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync()
    {
        await Get<AppStartup>().EnsureStartedAsync();
        _universe = await Get<UniverseService>().CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var structure = await Get<UniverseService>().GetStructureRowsAsync(_universe.Id);
        _types = structure.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        _series = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        _outline = await Get<NodeService>().CreateAsync(_series.NodeId, _types["planningDocument"], "Outline");
        _person = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Kaladin");
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    private Task<UniverseModel> ModelAsync() => Get<UniverseLoader>().LoadAsync(_universe.Id);

    [Fact]
    public async Task The_shortcut_help_lists_every_shortcut_even_outside_a_universe_F102()
    {
        var quick = RenderQuick(inUniverse: false);

        await quick.InvokeAsync(Get<SessionState>().RequestShortcutHelp);

        quick.WaitForElement(".rl-shortcuts");
        Assert.Equal(UI.Services.Shortcuts.All.Select(x => x.Keys), quick.FindAll(".rl-shortcuts kbd").Select(k => k.TextContent));
    }

    // ---- Quick add (F-25) and Quick open (F-48) ----

    private IRenderedComponent<QuickActions> RenderQuick(bool inUniverse = true)
    {
        Get<SessionState>().CurrentUniverse = inUniverse ? _universe.Id : null;
        return Render<QuickActions>();
    }

    private static void AddByName(IRenderedComponent<QuickActions> quick, string name)
    {
        quick.Find("input.rl-editor-name").Input(name);
        quick.FindAll(".rl-modal-footer .rz-button").Single(b => b.TextContent.Contains("Add", StringComparison.Ordinal)).Click();
    }

    [Fact]
    public async Task Quick_add_creates_a_top_level_item_and_tells_the_open_lists_F25_3()
    {
        var quick = RenderQuick();
        var changed = new List<Guid>();
        Get<SessionState>().UniverseChanged += changed.Add;

        await quick.InvokeAsync(Get<SessionState>().RequestQuickAdd);
        quick.WaitForElement(".rl-modal");
        AddByName(quick, "Shallan");

        quick.WaitForAssertion(() => Assert.Empty(quick.FindAll(".rl-modal")));
        var model = await ModelAsync();
        Assert.True(model.HasTopLevelName(_types["person"], "Shallan"));
        Assert.Equal([_universe.Id], changed);
        Assert.Contains(Get<NotificationService>().Messages, m => m.Summary == "Added");
    }

    [Fact]
    public async Task Quick_add_refuses_a_name_the_type_already_has_ignoring_case_F25_3()
    {
        var quick = RenderQuick();
        await quick.InvokeAsync(Get<SessionState>().RequestQuickAdd);
        quick.WaitForElement(".rl-modal");

        AddByName(quick, "KALADIN");

        quick.WaitForAssertion(() => Assert.Contains("already", quick.Find(".rl-modal .rl-error").TextContent, StringComparison.Ordinal));
        var model = await ModelAsync();
        Assert.Single(model.Children(model.Root.NodeId), n => n.NodeTypeId == _types["person"]);
    }

    [Fact]
    public async Task Quick_add_does_nothing_on_the_dashboard_F25()
    {
        var quick = RenderQuick(inUniverse: false);

        await quick.InvokeAsync(Get<SessionState>().RequestQuickAdd);
        await quick.InvokeAsync(Get<SessionState>().RequestQuickOpen);

        Assert.Empty(quick.FindAll(".rl-modal"));
    }

    [Fact]
    public async Task Quick_open_narrows_to_a_document_and_opens_it_F48()
    {
        var quick = RenderQuick();
        await quick.InvokeAsync(Get<SessionState>().RequestQuickOpen);
        quick.WaitForElement(".rl-picker-list li");

        quick.Find("input.rl-picker-input").Input("storm outline");
        var option = quick.WaitForElement(".rl-picker-list li");
        Assert.Contains("Series Stormlight - Outline", option.TextContent, StringComparison.Ordinal);
        option.Click();

        quick.WaitForAssertion(() => Assert.EndsWith(DocumentUrls.Document(_universe.Id, _outline.NodeId), Get<NavigationManager>().Uri, StringComparison.Ordinal));
        Assert.Empty(quick.FindAll(".rl-modal"));
    }

    [Fact]
    public async Task Quick_open_says_when_nothing_matches_F104_1()
    {
        var quick = RenderQuick();
        await quick.InvokeAsync(Get<SessionState>().RequestQuickOpen);
        quick.WaitForElement(".rl-picker-input");

        quick.Find("input.rl-picker-input").Input("no such document");

        Assert.Contains("No results found", quick.Find(".rl-picker-none").TextContent, StringComparison.Ordinal);
    }

    // ---- References (F-50 to F-53) ----

    [Fact]
    public async Task A_read_only_universe_lists_references_but_offers_no_way_to_change_them_F05_5()
    {
        var model = await ModelAsync();
        await Get<ReferenceService>().AddAsync(_outline.NodeId, _person.NodeId, model.DocumentReferenceType(model.Node(_outline.NodeId)!)!.Id);
        var readOnly = UniverseModel.Create(
            model.Universe, model.Structure, await Get<SnapshotService>().GetUniverseNodesAsync(_universe.Id),
            await Get<SettingsService>().GetPaletteAsync(_universe.Id), readOnly: new ReadOnlyReason(ReadOnlyKind.ProtectedInTestBuild, "Read-only."));

        var panel = Render<ReferencesPanel>(p => p
            .Add(c => c.Model, readOnly)
            .Add(c => c.Document, readOnly.Node(_outline.NodeId)!)
            .Add(c => c.PlainText, () => "Kaladin"));

        panel.WaitForAssertion(() => Assert.Contains("Kaladin", panel.Find(".rl-ref-list").TextContent, StringComparison.Ordinal));
        Assert.Empty(panel.FindAll("button"));
        Assert.Empty(panel.FindAll("input"));
    }

    [Fact]
    public async Task A_read_only_universe_shows_an_item_but_offers_no_way_to_edit_or_delete_it_F05_5()
    {
        var model = await ModelAsync();
        var readOnly = UniverseModel.Create(
            model.Universe, model.Structure, await Get<SnapshotService>().GetUniverseNodesAsync(_universe.Id),
            await Get<SettingsService>().GetPaletteAsync(_universe.Id), readOnly: new ReadOnlyReason(ReadOnlyKind.ProtectedInTestBuild, "Read-only."));
        var node = readOnly.Node(_series.NodeId)!;
        var editor = new NodeEditor();
        editor.Load(node);

        var panel = Render<SidePanel>(p => p.Add(c => c.Model, readOnly).Add(c => c.Node, node).Add(c => c.Editor, editor));

        Assert.True(panel.Find("input.rl-editor-name").HasAttribute("readonly"));
        Assert.True(panel.Find("textarea.rl-editor-description").HasAttribute("readonly"));
        Assert.Empty(panel.FindAll(".rl-tag-button"));
        panel.Find(".rl-menu > button").Click();
        Assert.DoesNotContain("Delete", panel.Find(".rl-menu").TextContent, StringComparison.Ordinal);
        foreach (var kind in readOnly.LinkKinds(node))
        {
            Assert.DoesNotContain($"{kind.Label}…", panel.Find(".rl-menu").TextContent, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_item_whose_type_is_a_document_can_be_written_from_its_own_panel_and_tree_row_F40()
    {
        // The Outline is a planning document, so its own page is the thing to write (no Edit-button child to open).
        var model = await ModelAsync();
        var node = model.Node(_outline.NodeId)!;
        var editor = new NodeEditor();
        editor.Load(node);

        var panel = Render<SidePanel>(p => p.Add(c => c.Model, model).Add(c => c.Node, node).Add(c => c.Editor, editor));

        Assert.Equal("Write Outline", panel.Find(".rl-write-button").GetAttribute("title")); // a button here (the web host draws a link)
        Assert.Equal(_outline.NodeId, model.WriteTarget(node)!.NodeId);
        Assert.Null(model.WriteTarget(model.Node(_person.NodeId)!)); // a person has no document of its own and no Edit-button child
    }

    private async Task<IRenderedComponent<ReferencesPanel>> RenderPanelAsync(NodeSnapshot document, string text = "")
    {
        var model = await ModelAsync();
        return Render<ReferencesPanel>(p => p
            .Add(c => c.Model, model)
            .Add(c => c.Document, model.Node(document.NodeId)!)
            .Add(c => c.PlainText, () => text));
    }

    [Fact]
    public async Task Auto_suggests_names_found_in_the_text_and_adds_the_checked_ones_F53()
    {
        var panel = await RenderPanelAsync(_outline, "Kaladin stood at the edge.");

        panel.Find(".rl-ref-add .rz-button").Click(); // Auto (the picker has none)
        panel.WaitForElement(".rl-suggest");
        Assert.Contains("Kaladin", panel.Find(".rl-suggest-list").TextContent, StringComparison.Ordinal);
        panel.Find(".rl-suggest-list input[type=checkbox]").Change(true);
        panel.FindAll(".rl-modal-footer .rz-button")[0].Click(); // Add 1

        panel.WaitForAssertion(() => Assert.Contains("Kaladin", panel.Find(".rl-ref-list").TextContent, StringComparison.Ordinal));
        var outgoing = await Get<ReferenceService>().GetOutgoingAsync(_outline.NodeId);
        Assert.Equal([_person.NodeId], outgoing.Select(r => r.TargetNodeId));
        Assert.Empty(panel.FindAll(".rl-suggest"));
    }

    [Fact]
    public async Task Auto_says_so_when_nothing_matches_F53()
    {
        var panel = await RenderPanelAsync(_outline, "Nothing relevant here.");

        panel.Find(".rl-ref-add .rz-button").Click();

        panel.WaitForElement(".rl-suggest");
        Assert.Contains("Nothing in the text matches", panel.Find(".rl-suggest").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reference_is_added_from_the_picker_and_removed_again_F51_F50()
    {
        var panel = await RenderPanelAsync(_outline);

        panel.Find("input.rl-picker-input").Input("kala");
        panel.WaitForElement(".rl-picker-list li").Click();
        panel.WaitForElement(".rl-ref-pending");
        panel.Find(".rl-ref-pending .rz-button").Click();

        panel.WaitForAssertion(() => Assert.Single(panel.FindAll(".rl-ref-row")));
        Assert.Single(await Get<ReferenceService>().GetOutgoingAsync(_outline.NodeId));

        // Already added: it isn't offered again (F-51.2).
        panel.Find("input.rl-picker-input").Input("kala");
        Assert.Contains("No results found", panel.Find(".rl-picker-none").TextContent, StringComparison.Ordinal);

        var remove = () => panel.Find(".rl-ref-row .rz-button");
        remove().Click(); // asks to confirm
        remove().Click();
        panel.WaitForAssertion(() => Assert.Empty(panel.FindAll(".rl-ref-row")));
        Assert.Empty(await Get<ReferenceService>().GetOutgoingAsync(_outline.NodeId));
    }

    [Fact]
    public async Task What_references_a_document_is_listed_F52()
    {
        var notes = await Get<NodeService>().CreateAsync(_series.NodeId, _types["planningDocument"], "Notes");
        var model = await ModelAsync();
        var type = model.DocumentReferenceType(model.Node(notes.NodeId)!)!;
        await Get<ReferenceService>().AddAsync(notes.NodeId, _outline.NodeId, type.Id);

        var panel = await RenderPanelAsync(_outline);

        Assert.Contains("Series Stormlight - Notes", panel.Markup, StringComparison.Ordinal);
    }

    // ---- History (F-47) ----

    private async Task<(Guid First, Guid Second)> TwoSavesAsync()
    {
        var documents = Get<DocumentService>();
        var start = (await documents.GetAsync(_outline.NodeId))!;
        var first = await documents.SaveAsync(start.RevisionId, "<p>One two three</p>");
        var second = await documents.SaveAsync(first.RevisionId, "<p>One two three four five</p>");
        return (first.RevisionId, second.RevisionId);
    }

    private IRenderedComponent<DocumentHistoryPage> OpenHistory(Guid? revision = null)
    {
        if (revision is { } id)
        {
            Get<NavigationManager>().NavigateTo(DocumentUrls.History(_universe.Id, _outline.NodeId, id));
        }

        var page = Render<DocumentHistoryPage>(p => p
            .Add(c => c.UniverseId, _universe.Id)
            .Add(c => c.NodeId, _outline.NodeId));
        page.WaitForElement(".rl-history-detail"); // the list shows first; the selected revision loads after it
        return page;
    }

    [Fact]
    public async Task The_history_lists_every_revision_newest_first_with_its_words_F47_1()
    {
        await TwoSavesAsync();

        var page = OpenHistory();

        var rows = page.FindAll(".rl-history-list tbody tr");
        Assert.Equal(3, rows.Count); // the empty first revision, and two saves
        Assert.Contains("5", rows[0].Children[1].TextContent, StringComparison.Ordinal);
        Assert.Contains("Current", rows[0].TextContent, StringComparison.Ordinal);
        Assert.Contains("3", rows[1].Children[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_revision_of_a_short_history_gets_its_changes_bar_the_first_included_F47_1()
    {
        await TwoSavesAsync();

        var page = OpenHistory();

        page.WaitForAssertion(() => Assert.All(page.FindAll(".rl-history-list tbody tr"), row => Assert.NotEmpty(row.QuerySelectorAll(".rl-changes-bar"))), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Selecting_a_revision_shows_its_text_and_its_change_from_the_one_before_F47_3()
    {
        var (first, second) = await TwoSavesAsync();

        var page = OpenHistory(second);

        Assert.Contains("One two three four five", page.Find(".rl-history-detail .rl-rendered").TextContent, StringComparison.Ordinal);
        page.FindAll(".rl-history-detail [role=tab]")[1].Click();
        page.WaitForAssertion(() => Assert.Contains("2 words added", page.Find(".rl-history-detail .rl-hint").TextContent, StringComparison.Ordinal));
        Assert.Contains("<ins>", page.Find(".rl-history-detail .rl-diff").InnerHtml, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task A_version_label_is_saved_on_blur_and_cleared_when_emptied_F47_4()
    {
        var (_, second) = await TwoSavesAsync();
        var page = OpenHistory(second);

        var box = page.Find("input.rl-version-input");
        box.Input("Sent to editor");
        box.Blur();

        page.WaitForAssertion(() => Assert.Equal("Sent to editor", Assert.Single(Get<DocumentService>().GetLabelsAsync(_outline.NodeId).GetAwaiter().GetResult()).Text));
        Assert.Contains("Sent to editor", page.Find(".rl-history-list tbody tr").TextContent, StringComparison.Ordinal);

        box = page.Find("input.rl-version-input");
        box.Input("");
        box.Blur();
        page.WaitForAssertion(() => Assert.Empty(Get<DocumentService>().GetLabelsAsync(_outline.NodeId).GetAwaiter().GetResult()));
    }

    private static void Confirm(IRenderedComponent<DocumentHistoryPage> page, string text, string confirmText)
    {
        // The button is offered once the page has compared the version with the current one, after the rest of the detail.
        page.WaitForAssertion(() => Assert.Contains(page.FindAll(".rl-history-label .rz-button"), b => b.TextContent.Contains(text, StringComparison.Ordinal)));
        page.FindAll(".rl-history-label .rz-button").Single(b => b.TextContent.Contains(text, StringComparison.Ordinal)).Click();
        // The button re-renders armed a moment after the first click.
        page.WaitForAssertion(() => Assert.Contains(page.FindAll(".rl-history-label .rz-button"), b => b.TextContent.Contains(confirmText, StringComparison.Ordinal)));
        page.FindAll(".rl-history-label .rz-button").Single(b => b.TextContent.Contains(confirmText, StringComparison.Ordinal)).Click();
    }

    [Fact]
    public async Task Restoring_an_earlier_version_makes_it_current_and_keeps_every_revision_F47_5()
    {
        var (first, second) = await TwoSavesAsync();
        var page = OpenHistory(first);

        Confirm(page, "Restore this version", "Click again to restore");

        page.WaitForAssertion(() => Assert.Contains("It is now the current version", page.Find(".rl-message-done").TextContent, StringComparison.Ordinal));
        var documents = Get<DocumentService>();
        Assert.Equal("One two three", (await documents.GetAsync(_outline.NodeId))!.PlainText.Trim());
        Assert.Equal(4, (await documents.GetRevisionsAsync(_outline.NodeId)).Count); // the empty one, two saves, and the restore
        Assert.Contains("five", (await documents.GetRevisionAsync(second)).PlainText, StringComparison.Ordinal); // what it replaced is still there
        var newest = page.FindAll(".rl-history-list tbody tr")[0];
        Assert.Contains("Current", newest.TextContent, StringComparison.Ordinal);
        Assert.Contains("3", newest.Children[1].TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_current_version_offers_no_restore_and_the_first_click_only_arms_it_F47_5()
    {
        var (first, second) = await TwoSavesAsync();

        var current = OpenHistory(second);
        current.WaitForElement(".rl-history-detail .rl-history-label", TimeSpan.FromSeconds(5));
        Assert.Empty(current.FindAll(".rl-history-label .rz-button"));

        var older = OpenHistory(first);
        older.WaitForElement(".rl-history-label .rz-button", TimeSpan.FromSeconds(5)); // the detail loads after the list
        older.FindAll(".rl-history-label .rz-button").Single().Click();
        Assert.Equal("One two three four five", (await Get<DocumentService>().GetAsync(_outline.NodeId))!.PlainText.Trim());
    }

    [Fact]
    public async Task A_version_with_the_same_text_as_the_current_says_so_instead_of_offering_restore_F47_5()
    {
        var documents = Get<DocumentService>();
        var start = (await documents.GetAsync(_outline.NodeId))!;
        var first = await documents.SaveAsync(start.RevisionId, "<p>Same words</p>");
        await documents.SaveAsync(first.RevisionId, "<p>Other words</p>");
        var third = await documents.SaveAsync((await documents.GetAsync(_outline.NodeId))!.RevisionId, "<p>Same words</p>");
        Assert.NotEqual(first.RevisionId, third.RevisionId);

        var page = OpenHistory(first.RevisionId);

        page.WaitForElement(".rl-history-detail .rl-hint", TimeSpan.FromSeconds(5)); // the detail loads after the list
        Assert.Empty(page.FindAll(".rl-history-label .rz-button"));
        Assert.Contains("same text as the current one", page.Find(".rl-history-detail .rl-hint").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restoring_when_someone_saved_since_it_was_opened_is_refused_and_says_why_F47_5()
    {
        var (first, second) = await TwoSavesAsync();
        var page = OpenHistory(first);
        await Get<DocumentService>().SaveAsync(second, "<p>Saved while the page was open</p>");

        Confirm(page, "Restore this version", "Click again to restore");

        page.WaitForAssertion(() => Assert.Contains("changed", page.Find("[role=alert]").TextContent, StringComparison.Ordinal));
        Assert.Equal("Saved while the page was open", (await Get<DocumentService>().GetAsync(_outline.NodeId))!.PlainText.Trim());
        Assert.Empty(page.FindAll(".rl-message-done"));
    }

    [Fact]
    public async Task An_unsent_draft_is_mentioned_because_restoring_keeps_it_F47_5()
    {
        var (first, second) = await TwoSavesAsync();
        await Get<DocumentService>().AutoSaveAsync(second, "<p>Typed but not saved</p>");

        var page = OpenHistory(first);

        page.WaitForAssertion(() => Assert.Contains("unsent draft", page.Find(".rl-history-detail .rl-hint").TextContent, StringComparison.Ordinal)); // the detail loads after the list
    }

    [Fact]
    public void The_history_of_a_node_that_is_not_a_document_is_refused()
    {
        var page = Render<DocumentHistoryPage>(p => p
            .Add(c => c.UniverseId, _universe.Id)
            .Add(c => c.NodeId, _person.NodeId));

        page.WaitForElement(".rl-message");
        Assert.Empty(page.FindAll(".rl-history-list"));
    }
}
