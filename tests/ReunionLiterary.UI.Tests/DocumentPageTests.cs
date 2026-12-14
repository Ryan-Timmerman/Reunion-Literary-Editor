using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Radzen.Blazor;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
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

    // Short timings, so the background work shows up within a test (the real ones are seconds). A test that needs
    // other ones replaces this before it opens the page.
    private EditorTimings _timings = new() { Tick = TimeSpan.FromMilliseconds(40), DraftDelay = TimeSpan.FromMilliseconds(80), DraftMaxWait = TimeSpan.FromSeconds(2) };

    public DocumentPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        Services.AddSingleton<EditorTimings>(_ => _timings);
        Services.AddScoped<IContentProtector, FailingProtector>(); // before the app's own (it only adds a default)
        Services.AddScoped<IUniverseAccess, SlowWritesAccess>();
        Services.AddReunionLocalApp(Path.Combine(_folder, "reunion.db"));
    }

    /// <summary>Stores text as it is, except that text with <see cref="FailureMarker"/> in it fails the way an unforeseen error would.</summary>
    private sealed class FailingProtector : IContentProtector
    {
        public string Protect(Guid universeId, string plaintext) =>
            plaintext.Contains(FailureMarker, StringComparison.Ordinal) ? throw new InvalidOperationException("Simulated failure.") : plaintext;

        public string Unprotect(Guid universeId, string stored) => stored;
    }

    private const string FailureMarker = "BOOM";

    /// <summary>
    /// Allows everything, but a write really waits (as one on a network database does). SQLite finishes in the same
    /// breath, so without this a second save would never start while the first is still writing.
    /// </summary>
    private sealed class SlowWritesAccess : IUniverseAccess
    {
        public async ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default)
        {
            if (required >= UniverseRole.Editor)
            {
                await Task.Delay(30, cancellationToken);
            }
        }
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
        // "Loading…" is also an .rl-message; only the page or a problem with its heading is an answer.
        page.WaitForAssertion(() => Assert.True(page.FindAll(".rl-doc, .rl-message h1").Count > 0));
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
    public async Task A_page_that_did_not_load_joins_no_presence_W_04_3()
    {
        var person = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var presence = Get<PresenceService>();

        var refused = Open(person.NodeId); // not a document: the page refuses it
        var missing = Open(Guid.CreateVersion7()); // no such node
        await Task.Delay(400); // the join is fire-and-forget; give it every chance to happen

        Assert.Empty(presence.Others(person.NodeId, null));
        Assert.Empty(presence.Others(missing.Instance.NodeId, null));
        Assert.Empty(refused.FindComponents<RadzenHtmlEditor>());
    }

    [Fact]
    public void A_page_that_loaded_joins_the_documents_presence_W_04_3()
    {
        var presence = Get<PresenceService>();

        Open();

        Assert.Single(presence.Others(_outline.NodeId, null)); // the signed-in user, seen from outside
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
    public async Task Only_more_or_less_of_the_same_whitespace_does_not_make_the_text_dirty_F43_3()
    {
        await SaveAsync("<p>Hello world</p>");
        var page = Open();

        await TypeAsync(page, "<p>Hello   world</p>\n");

        Assert.False(SaveEnabled(page));
    }

    [Theory]
    [InlineData("<p>hello world</p>")]      // a letter's case
    [InlineData("<p>Helloworld</p>")]       // a space removed
    [InlineData("<p>Hel lo world</p>")]     // a space added
    public async Task A_change_of_case_or_of_a_space_can_be_saved_and_kept_in_the_draft_F43_3(string edited)
    {
        await SaveAsync("<p>Hello world</p>");
        var page = Open();

        await TypeAsync(page, edited);

        Assert.True(SaveEnabled(page));
        page.WaitForAssertion(() => Assert.Equal(edited, Documents.GetAutoSaveAsync(_outline.NodeId).GetAwaiter().GetResult()?.ContentHtml), TimeSpan.FromSeconds(5));

        page.Find(".rl-doc-title-row .rz-button").Click();

        page.WaitForAssertion(() => Assert.Equal(edited, Documents.GetAsync(_outline.NodeId).GetAwaiter().GetResult()!.ContentHtml));
    }

    [Fact]
    public async Task Saving_by_a_shortcut_redraws_the_page_because_no_event_does_it_for_it_F43()
    {
        var page = Open();
        await TypeAsync(page, "<p>Typed, then Ctrl+S</p>");
        Assert.True(SaveEnabled(page));

        // Ctrl+S is a callback of the HotKeys package, not an event of the page: nothing but the page itself redraws it.
        await page.InvokeAsync(() => page.Instance.SaveNowAsync());

        Assert.False(SaveEnabled(page));
        Assert.Contains("Saved", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_conflict_found_by_a_shortcut_save_is_shown_at_once_W04_5()
    {
        await SaveAsync("<p>Start</p>");
        var page = Open();
        await TypeAsync(page, "<p>Start and my addition</p>");
        await SaveAsync("<p>Start and their addition</p>");

        await page.InvokeAsync(() => page.Instance.SaveNowAsync());

        Assert.NotEmpty(page.FindAll(".rl-conflict"));
    }

    [Fact]
    public async Task Two_saves_in_a_row_make_one_revision_not_two_F43_4()
    {
        var page = Open();
        var before = (await Documents.GetHistoryAsync(_outline.NodeId)).Count;
        await TypeAsync(page, "<p>Double clicked</p>");

        // A double-click, or a held Ctrl+S: the second starts while the first is still writing.
        await page.InvokeAsync(() => Task.WhenAll(page.Instance.SaveNowAsync(), page.Instance.SaveNowAsync()));

        Assert.Equal(before + 1, (await Documents.GetHistoryAsync(_outline.NodeId)).Count);
    }

    [Fact]
    public async Task A_failure_nobody_expected_in_the_background_is_shown_and_the_drafts_go_on_F44()
    {
        var page = Open();

        await TypeAsync(page, "<p>" + FailureMarker + "</p>");
        page.WaitForAssertion(() => Assert.Contains("Something unexpected went wrong", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));

        // The timer is still running: the next text reaches the draft, and the message goes.
        await TypeAsync(page, "<p>Typed on, fine</p>");
        page.WaitForAssertion(() => Assert.Equal("<p>Typed on, fine</p>", Documents.GetAutoSaveAsync(_outline.NodeId).GetAwaiter().GetResult()?.ContentHtml), TimeSpan.FromSeconds(5));
        page.WaitForAssertion(() => Assert.DoesNotContain("went wrong", page.Find(".rl-doc-status").TextContent, StringComparison.Ordinal), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Text_not_yet_in_the_draft_is_written_as_the_page_closes_F44()
    {
        _timings = new EditorTimings { Tick = TimeSpan.FromHours(1), DraftDelay = TimeSpan.FromHours(1), DraftMaxWait = TimeSpan.FromHours(1) };
        var page = Open();
        await TypeAsync(page, "<p>Typed just before closing</p>");
        Assert.Null(await Documents.GetAutoSaveAsync(_outline.NodeId)); // the timers haven't had their turn

        await DisposeComponentsAsync();

        Assert.Equal("<p>Typed just before closing</p>", (await Documents.GetAutoSaveAsync(_outline.NodeId))?.ContentHtml);
    }

    [Fact]
    public async Task Leaving_through_a_link_writes_the_draft_first_F43()
    {
        _timings = new EditorTimings { Tick = TimeSpan.FromHours(1), DraftDelay = TimeSpan.FromHours(1), DraftMaxWait = TimeSpan.FromHours(1) };
        var page = Open();
        await TypeAsync(page, "<p>Typed before a click on a link</p>");

        Get<NavigationManager>().NavigateTo("universe/elsewhere");

        page.WaitForAssertion(() => Assert.Equal("<p>Typed before a click on a link</p>", Documents.GetAutoSaveAsync(_outline.NodeId).GetAwaiter().GetResult()?.ContentHtml));
    }

    [Fact]
    public async Task During_an_import_the_user_is_told_once_and_can_then_leave_F44()
    {
        _timings = new EditorTimings { Tick = TimeSpan.FromHours(1), DraftDelay = TimeSpan.FromHours(1), DraftMaxWait = TimeSpan.FromHours(1) };
        var page = Open();
        await TypeAsync(page, "<p>Typed during an import</p>");
        Get<ImportJobs>().Track(Get<ICurrentUser>().UserId, "big.trw3", "Big"); // writes wait for it
        var navigation = Get<NavigationManager>();
        var here = navigation.Uri;

        navigation.NavigateTo("universe/elsewhere");

        page.WaitForAssertion(() => Assert.Contains("leave again", page.Find(".rl-doc-error").TextContent, StringComparison.Ordinal));
        Assert.Equal(here, navigation.Uri); // told, and still here

        navigation.NavigateTo("universe/elsewhere");

        page.WaitForAssertion(() => Assert.EndsWith("universe/elsewhere", navigation.Uri, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_draft_that_is_only_an_older_revision_is_dropped_not_offered_F44_2()
    {
        var older = await SaveAsync("<p>Older text</p>");
        await SaveAsync("<p>Newer text</p>"); // saving clears the draft: it is written after
        await Documents.AutoSaveAsync(older.RevisionId, "<p>Older text</p>");

        var page = Open();

        Assert.Empty(page.FindAll(".rl-draft-offer"));
        Assert.Equal("<p>Newer text</p>", EditorHtml(page)); // not the old text, shown as if it were current
        Assert.Null(await Documents.GetAutoSaveAsync(_outline.NodeId));
    }

    [Fact]
    public async Task Something_added_elsewhere_reaches_the_references_panel_F25_3()
    {
        var page = Open();
        var person = await Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["person"], "Kaladin");

        Get<SessionState>().NotifyUniverseChanged(_universe.Id);

        page.WaitForAssertion(() => Assert.NotNull(page.FindComponent<ReunionLiterary.UI.Components.ReferencesPanel>().Instance.Model.Node(person.NodeId)));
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
        await Documents.AutoSaveAsync(saved.RevisionId, "<p>Same   text</p>\n");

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
        page.WaitForAssertion(() => Assert.Equal("<p>Start and my addition</p>", Documents.GetAsync(_outline.NodeId).GetAwaiter().GetResult()!.ContentHtml)); // the write may still be going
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
