using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Radzen.Blazor;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Hosting;
using ReunionLiterary.UI.Pages;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>
/// The document page's flows with bUnit, on a real local database: opening (F-42), explicit save with the optimistic
/// check (F-43, W-04), the draft and its offer (F-44), the conflict screen (W-04.5), the live count (F-45), and rename.
/// </summary>
public sealed class DocumentPageTests : BunitContext, IAsyncLifetime
{
    private readonly string _folder = LocalApp.NewFolder();
    private UniverseSummary _universe = default!;
    private Dictionary<string, Guid> _types = default!;
    private NodeSnapshot _outline = default!;

    public DocumentPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Short timings, so the background work shows up within a test (the real ones are seconds).
        Services.AddSingleton(new EditorTimings { Tick = TimeSpan.FromMilliseconds(40), DraftDelay = TimeSpan.FromMilliseconds(80), DraftMaxWait = TimeSpan.FromSeconds(2) });
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    public async ValueTask InitializeAsync()
    {
        await Get<AppStartup>().EnsureStartedAsync();
        _universe = await Get<UniverseService>().CreateFromTemplateAsync(Core.Structures.BuiltInTemplates.TrwEdit3ClassicId, "Saga");
        var structure = await Get<UniverseService>().GetStructureRowsAsync(_universe.Id);
        _types = structure.NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        var series = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        _outline = await Get<NodeService>().CreateAsync(series.NodeId, _types["planningDocument"], "Outline");
    }

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        LocalApp.DeleteFolder(_folder);
    }

    private T Get<T>()
        where T : notnull => Services.GetRequiredService<T>();

    private DocumentService Documents => Get<DocumentService>();

    /// <summary>Saves <paramref name="html"/> as the document's next revision, as an earlier session would have.</summary>
    private async Task<DocumentSnapshot> SaveAsync(string html)
    {
        var current = (await Documents.GetAsync(_outline.NodeId))!;
        return await Documents.SaveAsync(current.RevisionId, html);
    }

    private IRenderedComponent<DocumentPage> Open(Guid? nodeId = null)
    {
        var page = Render<DocumentPage>(p => p
            .Add(c => c.UniverseId, _universe.Id)
            .Add(c => c.NodeId, nodeId ?? _outline.NodeId));
        page.WaitForAssertion(() => Assert.True(page.FindAll(".rl-doc, .rl-message").Count > 0));
        return page;
    }

    /// <summary>The user typing: the editor reports its new HTML.</summary>
    private static Task TypeAsync(IRenderedComponent<DocumentPage> page, string html)
    {
        var editor = page.FindComponent<RadzenHtmlEditor>();
        return page.InvokeAsync(() => editor.Instance.ValueChanged.InvokeAsync(html));
    }

    private static string EditorHtml(IRenderedComponent<DocumentPage> page) => page.FindComponent<RadzenHtmlEditor>().Instance.Value ?? "";

    private static void Click(IRenderedComponent<DocumentPage> page, string selector, string text) =>
        page.FindAll(selector).Single(b => b.TextContent.Contains(text, StringComparison.Ordinal)).Click();

    private static bool SaveEnabled(IRenderedComponent<DocumentPage> page) => !page.Find(".rl-doc-title-row .rz-button").HasAttribute("disabled");

    [Fact]
    public async Task A_document_opens_with_its_saved_text_F42()
    {
        await SaveAsync("<p>Kaladin watched the storm.</p>");

        var page = Open();

        Assert.Equal("<p>Kaladin watched the storm.</p>", EditorHtml(page));
        Assert.Contains("4 words", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal);
        Assert.False(SaveEnabled(page));
    }

    [Fact]
    public async Task A_node_that_is_not_a_document_is_refused_F42()
    {
        var person = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");

        var page = Open(person.NodeId);

        Assert.Contains("This isn't a document", page.Find(".rl-message").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindComponents<RadzenHtmlEditor>());
    }

    [Fact]
    public async Task Typing_enables_Save_and_Save_writes_a_new_revision_F43()
    {
        var page = Open();
        var before = (await Documents.GetAsync(_outline.NodeId))!;

        await TypeAsync(page, "<p>One two three</p>");
        Assert.True(SaveEnabled(page));

        page.Find(".rl-doc-title-row .rz-button").Click();

        page.WaitForAssertion(() => Assert.False(SaveEnabled(page)));
        var after = (await Documents.GetAsync(_outline.NodeId))!;
        Assert.NotEqual(before.RevisionId, after.RevisionId);
        Assert.Equal(3, after.WordCount);
        Assert.Contains("Saved", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whitespace_and_case_alone_do_not_make_the_text_dirty_F43_3()
    {
        await SaveAsync("<p>Hello world</p>");
        var page = Open();

        await TypeAsync(page, "<p>hello   WORLD</p>");

        Assert.False(SaveEnabled(page));
    }

    [Fact]
    public async Task Text_too_long_to_send_is_refused_with_a_message_not_a_crash()
    {
        var page = Open();

        await TypeAsync(page, "<p>" + new string('a', Core.Text.DocumentMetrics.MaxHtmlLength) + "</p>");
        page.Find(".rl-doc-title-row .rz-button").Click();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-doc-error")));
        Assert.Equal(0, (await Documents.GetAsync(_outline.NodeId))!.WordCount);
    }

    [Fact]
    public async Task Unsaved_text_reaches_the_draft_after_a_pause_F44()
    {
        var page = Open();

        await TypeAsync(page, "<p>Not saved yet</p>");

        page.WaitForAssertion(() => Assert.NotNull(Documents.GetAutoSaveAsync(_outline.NodeId).GetAwaiter().GetResult()), TimeSpan.FromSeconds(5));
        Assert.Contains("Draft saved", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal);
        var saved = (await Documents.GetAsync(_outline.NodeId))!;
        Assert.Equal(0, saved.WordCount); // the draft is not a save
    }

    [Fact]
    public async Task The_status_bar_counts_words_as_the_user_types_F45()
    {
        var page = Open();

        await TypeAsync(page, "<p>One two three four</p>");

        page.WaitForAssertion(() => Assert.Contains("4 words", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
        Assert.Contains("+4", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_draft_that_differs_is_offered_and_loading_it_fills_the_editor_F44_2()
    {
        var saved = await SaveAsync("<p>Saved text</p>");
        await Documents.AutoSaveAsync(saved.RevisionId, "<p>Draft text that is longer</p>");

        var page = Open();

        Assert.NotEmpty(page.FindAll(".rl-draft-offer"));
        Assert.Empty(page.FindComponents<RadzenHtmlEditor>()); // nothing is editable until the user chooses

        Click(page, ".rl-draft-offer .rz-button", "Load the draft");

        page.WaitForAssertion(() => Assert.Equal("<p>Draft text that is longer</p>", EditorHtml(page)));
        Assert.True(SaveEnabled(page)); // the draft is unsaved text
    }

    [Fact]
    public async Task Using_the_saved_version_discards_the_draft_F44_2()
    {
        var saved = await SaveAsync("<p>Saved text</p>");
        await Documents.AutoSaveAsync(saved.RevisionId, "<p>Draft text that is longer</p>");
        var page = Open();

        // The second button; its text changes to the confirmation after the first click.
        var use = () => page.FindAll(".rl-draft-offer .rz-button")[1];
        use().Click(); // asks to confirm
        use().Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".rl-draft-offer")));
        Assert.Null(await Documents.GetAutoSaveAsync(_outline.NodeId));
        Assert.Equal("<p>Saved text</p>", EditorHtml(page));
    }

    [Fact]
    public async Task A_draft_equal_to_the_saved_text_is_dropped_quietly_F44_2()
    {
        var saved = await SaveAsync("<p>Same text</p>");
        await Documents.AutoSaveAsync(saved.RevisionId, "<p>same   TEXT</p>");

        var page = Open();

        Assert.Empty(page.FindAll(".rl-draft-offer"));
        Assert.Null(await Documents.GetAutoSaveAsync(_outline.NodeId));
    }

    [Fact]
    public async Task A_save_after_someone_elses_shows_the_conflict_and_keeps_the_users_text_W04_5()
    {
        await SaveAsync("<p>Start</p>");
        var page = Open();
        await TypeAsync(page, "<p>Start and my addition</p>");

        await SaveAsync("<p>Start and their addition</p>"); // someone else, meanwhile
        page.Find(".rl-doc-title-row .rz-button").Click();

        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-conflict")));
        Assert.Contains("their addition", page.Find(".rl-conflict-text.rl-rendered").InnerHtml, StringComparison.Ordinal);
        Assert.Equal("<p>Start and their addition</p>", (await Documents.GetAsync(_outline.NodeId))!.ContentHtml); // theirs is untouched
        Assert.Equal("<p>Start and my addition</p>", (await Documents.GetAutoSaveAsync(_outline.NodeId))!.ContentHtml); // mine is kept
        Assert.Equal("<p>Start and my addition</p>", EditorHtml(page));
    }

    [Fact]
    public async Task Saving_mine_over_theirs_keeps_theirs_in_history_W04_5()
    {
        await SaveAsync("<p>Start</p>");
        var page = Open();
        await TypeAsync(page, "<p>Start and my addition</p>");
        await SaveAsync("<p>Start and their addition</p>");
        page.Find(".rl-doc-title-row .rz-button").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-conflict")));

        // Keep editing, Save mine over theirs, Take theirs; the last two ask to confirm, changing their text.
        var over = () => page.FindAll(".rl-conflict .rz-button")[1];
        over().Click(); // asks to confirm
        over().Click();

        page.WaitForAssertion(() => Assert.Empty(page.FindAll(".rl-conflict")));
        Assert.Equal("<p>Start and my addition</p>", (await Documents.GetAsync(_outline.NodeId))!.ContentHtml);
        var texts = (await Documents.GetHistoryAsync(_outline.NodeId)).Select(r => r.ContentHtml).ToList();
        Assert.Contains("<p>Start and their addition</p>", texts);
    }

    [Fact]
    public async Task Taking_theirs_replaces_the_editor_text_and_drops_the_draft_W04_5()
    {
        await SaveAsync("<p>Start</p>");
        var page = Open();
        await TypeAsync(page, "<p>Start and my addition</p>");
        await SaveAsync("<p>Start and their addition</p>");
        page.Find(".rl-doc-title-row .rz-button").Click();
        page.WaitForAssertion(() => Assert.NotEmpty(page.FindAll(".rl-conflict")));

        var take = () => page.FindAll(".rl-conflict .rz-button")[2];
        take().Click();
        take().Click();

        page.WaitForAssertion(() => Assert.Equal("<p>Start and their addition</p>", EditorHtml(page)));
        Assert.Null(await Documents.GetAutoSaveAsync(_outline.NodeId));
        Assert.False(SaveEnabled(page));
    }

    [Fact]
    public async Task Renaming_the_document_from_its_title_saves_it_F42()
    {
        var page = Open();

        var title = page.Find("input.rl-doc-title");
        title.Input("Chapter plan");
        title.Blur();

        page.WaitForAssertion(() => Assert.Equal("Chapter plan", Get<SnapshotService>().GetNodeAsync(_outline.NodeId).GetAwaiter().GetResult()!.Name));
    }

    [Fact]
    public async Task A_blank_title_goes_back_to_the_name_F42()
    {
        var page = Open();

        var title = page.Find("input.rl-doc-title");
        title.Input("   ");
        title.Blur();

        page.WaitForAssertion(() => Assert.Equal("Outline", page.Find("input.rl-doc-title").GetAttribute("value")));
        Assert.Equal("Outline", (await Get<SnapshotService>().GetNodeAsync(_outline.NodeId))!.Name);
    }

    [Fact]
    public void The_breadcrumb_names_where_the_document_belongs_F42()
    {
        var page = Open();

        var crumbs = page.Find(".rl-breadcrumb").TextContent;

        Assert.Contains("Series", crumbs, StringComparison.Ordinal);
        Assert.Contains("Stormlight", crumbs, StringComparison.Ordinal);
    }
}
