using ReunionLiterary.Core.Ordering;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Importer.Legacy;
using ReunionLiterary.Importer.Tests.Infrastructure;
using static ReunionLiterary.Importer.Tests.Infrastructure.LegacyFixture;

namespace ReunionLiterary.Importer.Tests;

/// <summary>Importing TRWEdit3 files (W-07, Appendix B) on synthetic files.</summary>
public sealed class ImporterTests : IAsyncLifetime
{
    private readonly LegacyFixture _file = new();
    private ImportHarness _h = null!;

    public async ValueTask InitializeAsync() => _h = await ImportHarness.CreateAsync();

    public async ValueTask DisposeAsync()
    {
        await _h.DisposeAsync();
        _file.Dispose();
    }

    /// <summary>Series 0 › Book 0 › Chapter 0 › Scene 0 with its story text (document 0), all at t = 10…14.</summary>
    private void AddScene()
    {
        _file.Series(0, "Series", 10);
        _file.Book(0, 0, "Book", 11);
        _file.Chapter(0, 0, "Chapter", 12);
        _file.Scene(0, 0, "Scene", 13);
        _file.DocMap(LegacyTable.Scenes, 0, 0, purpose: 0, "Story", 14);
        _file.Document(0, "<p>Once upon a time</p>", 14);
    }

    private async Task<string> TypeOfAsync(ImportReport report, string key)
    {
        var node = (await _h.Snapshots.GetNodeAsync(report.NodeIds[key]))!;
        var structure = await _h.Universes.GetStructureRowsAsync(report.UniverseId);
        return structure.NodeTypes.Single(t => t.Id == node.NodeTypeId).SystemKey!;
    }

    [Fact]
    public async Task Maps_every_legacy_table_to_its_node_type_B3()
    {
        AddScene();
        for (var conceptType = 0; conceptType <= 5; conceptType++)
        {
            _file.Concept(conceptType, conceptType, $"Concept {conceptType}", 20);
        }

        _file.Scratchpad(0, "Pad", 21);
        _file.DocMap(LegacyTable.Books, 0, 1, purpose: 2, "Book plan", 22);
        _file.DocMap(LegacyTable.Concepts, 4, 2, purpose: 6, "Faction notes", 22);
        _file.DocMap(LegacyTable.Scratchpads, 0, 3, purpose: 5, "Pad doc", 22);
        for (var documentsId = 1; documentsId <= 3; documentsId++)
        {
            _file.Document(documentsId, "<p>Notes</p>", 22);
        }

        var report = await _h.ImportAsync(_file);

        Assert.True(report.Passed, report.ToText());
        Assert.Empty(report.Warnings);
        string[] expected = ["concept", "person", "place", "item", "faction", "event"];
        for (var conceptType = 0; conceptType <= 5; conceptType++)
        {
            Assert.Equal(expected[conceptType], await TypeOfAsync(report, $"concepts:{conceptType}"));
        }

        Assert.Equal("topic", await TypeOfAsync(report, "scratchpads:0"));
        Assert.Equal("storyText", await TypeOfAsync(report, "documents:0"));
        Assert.Equal("planningDocument", await TypeOfAsync(report, "documents:1"));
        Assert.Equal(report.NodeIds["books:0"], (await _h.Snapshots.GetNodeAsync(report.NodeIds["documents:1"]))!.ParentNodeId);
        Assert.Equal(report.NodeIds["concepts:4"], (await _h.Snapshots.GetNodeAsync(report.NodeIds["documents:2"]))!.ParentNodeId);
        var root = (await _h.Universes.GetAsync(report.UniverseId)).RootNodeId;
        Assert.Equal(root, (await _h.Snapshots.GetNodeAsync(report.NodeIds["series:0"]))!.ParentNodeId);
    }

    [Fact]
    public async Task The_universe_is_named_after_the_file_and_created_at_its_oldest_time_B4_1()
    {
        AddScene();

        var report = await _h.ImportAsync(_file);

        var universe = await _h.Universes.GetAsync(report.UniverseId);
        Assert.Equal("Fixture Universe", universe.Name);
        Assert.Equal(At(10), universe.CreatedAt);
        Assert.Equal(_h.UserId, universe.OwnerUserId);
    }

    [Fact]
    public async Task Each_legacy_row_is_a_revision_at_its_original_time_B4_3()
    {
        AddScene();
        _file.Series(0, "Series renamed", 100);

        var report = await _h.ImportAsync(_file);
        var series = report.NodeIds["series:0"];

        Assert.Equal("Series", (await _h.Snapshots.GetNodeAsync(series, At(50)))!.Name);
        Assert.Equal("Series renamed", (await _h.Snapshots.GetNodeAsync(series))!.Name);
        Assert.Equal([At(10), At(100)], (await _h.Snapshots.GetHistoryAsync(series)).Select(r => r.ValidFrom));
        Assert.Equal(0, report.TimesAdjusted);
    }

    [Fact]
    public async Task Times_are_moved_only_to_keep_chains_increasing_and_children_after_parents()
    {
        AddScene();
        _file.Series(0, "Same second", 10);        // the same time as the first revision
        _file.Book(1, 0, "Older than its series", 5);

        var report = await _h.ImportAsync(_file);

        var series = await _h.Snapshots.GetHistoryAsync(report.NodeIds["series:0"]);
        Assert.Equal([At(10), At(10).AddTicks(10)], series.Select(r => r.ValidFrom));
        Assert.Equal(At(10), (await _h.Snapshots.GetHistoryAsync(report.NodeIds["books:1"]))[0].ValidFrom);
        Assert.Equal(2, report.TimesAdjusted);
    }

    [Fact]
    public async Task Tags_are_decoded_B4_4()
    {
        _file.Series(0, "Tagged", 10, tag: 1234);

        var report = await _h.ImportAsync(_file);

        var tag = (await _h.Snapshots.GetNodeAsync(report.NodeIds["series:0"]))!.Tag;
        Assert.Equal(new Tag((TagShape)2, fill: 4, stroke: 3, background: 1), tag);
    }

    [Fact]
    public async Task Siblings_keep_their_legacy_order_B4_5()
    {
        _file.Series(0, "Series", 10);
        _file.Book(0, 0, "Book", 11);
        _file.Chapter(0, 0, "Third", 12, sort: 2);
        _file.Chapter(1, 0, "First", 12, sort: 0);
        _file.Chapter(2, 0, "Second", 12, sort: 1);
        _file.Chapter(3, 0, "Fourth (same sort, higher ID)", 12, sort: 2);

        var report = await _h.ImportAsync(_file);

        var children = await _h.Snapshots.GetChildrenAsync(report.NodeIds["books:0"]);
        Assert.Equal(["First", "Second", "Third", "Fourth (same sort, higher ID)"], children.OrderBy(c => c.Sort, SortKey.Comparer).Select(c => c.Name));
    }

    [Fact]
    public async Task A_moved_scene_keeps_its_old_parent_in_history()
    {
        AddScene();
        _file.Chapter(1, 0, "Other chapter", 12);
        _file.Scene(0, 1, "Scene", 50);

        var report = await _h.ImportAsync(_file);
        var scene = report.NodeIds["scenes:0"];

        Assert.Equal(report.NodeIds["chapters:0"], (await _h.Snapshots.GetNodeAsync(scene, At(20)))!.ParentNodeId);
        Assert.Equal(report.NodeIds["chapters:1"], (await _h.Snapshots.GetNodeAsync(scene))!.ParentNodeId);
    }

    [Fact]
    public async Task Deleting_a_chapter_deletes_what_is_under_it_at_the_same_time_A4()
    {
        AddScene();
        _file.Chapter(0, 0, "Chapter", 100, active: false);

        var report = await _h.ImportAsync(_file);

        Assert.True(report.Passed, report.ToText());
        foreach (var key in new[] { "chapters:0", "scenes:0", "documents:0" })
        {
            var node = (await _h.Snapshots.GetNodeAsync(report.NodeIds[key]))!;
            Assert.True(node.IsDeleted, key);
            Assert.Equal(At(100), node.ValidFrom);
        }

        // Deleted together, so restored together.
        await _h.Nodes.UndeleteAsync(report.NodeIds["chapters:0"]);
        Assert.False((await _h.Snapshots.GetNodeAsync(report.NodeIds["documents:0"]))!.IsDeleted);
    }

    [Fact]
    public async Task A_live_node_left_under_a_deleted_parent_is_deleted_with_a_warning()
    {
        AddScene();
        _file.Chapter(0, 0, "Chapter", 100, active: false);
        _file.Scene(0, 0, "Edited after its chapter was deleted", 200);

        var report = await _h.ImportAsync(_file);

        Assert.True(report.Passed, report.ToText());
        Assert.True((await _h.Snapshots.GetNodeAsync(report.NodeIds["scenes:0"]))!.IsDeleted);
        Assert.Contains(report.Warnings, w => w.Contains("scenes:0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_live_scene_ends_with_exactly_one_story_text()
    {
        AddScene();
        _file.Scene(1, 0, "No story text", 13);
        _file.DocMap(LegacyTable.Scenes, 0, 5, purpose: 0, "Second story text", 30);

        var report = await _h.ImportAsync(_file);

        Assert.True(report.Passed, report.ToText());
        Assert.Equal("storyText", await TypeOfAsync(report, "scenes:1:storyText"));
        Assert.Equal("planningDocument", await TypeOfAsync(report, "documents:0"));
        Assert.Equal("storyText", await TypeOfAsync(report, "documents:5"));
        Assert.Equal(2, report.Warnings.Count(w => w.Contains("story text", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Document_revisions_and_labels_carry_over_B4_6()
    {
        AddScene();
        var second = _file.Document(0, "<p>Once upon a <b>later</b> time</p>", 40);
        _file.VersionTag(second, "Draft 1", 41);
        _file.VersionTag(second, "", 42);           // an empty label removes it
        _file.VersionTag(second, "Draft 2", 43);
        _file.AutoSave(second, 0, "<p>not imported</p>", 44);

        var report = await _h.ImportAsync(_file);
        var story = report.NodeIds["documents:0"];

        var history = await _h.Documents.GetHistoryAsync(story);
        Assert.Equal([At(14), At(40)], history.Select(d => d.ValidFrom));
        Assert.Equal([4, 5], history.Select(d => d.WordCount));
        Assert.Equal("Draft 1", Assert.Single(await _h.Documents.GetLabelsAsync(story, At(41.5))).Text);
        Assert.Empty(await _h.Documents.GetLabelsAsync(story, At(42.5)));
        Assert.Equal("Draft 2", Assert.Single(await _h.Documents.GetLabelsAsync(story)).Text);
        Assert.Null(await _h.Documents.GetAutoSaveAsync(story));
        Assert.Equal(1, report.AutoSavesSkipped);
    }

    [Fact]
    public async Task Imported_html_is_sanitized_F41_3()
    {
        AddScene();
        _file.Document(0, "<P>Safe<SCRIPT>alert(1)</SCRIPT> <IMG src=\"https://example.com/x.png\"></P>", 40);

        var report = await _h.ImportAsync(_file);

        Assert.Equal("<p>Safe <img></p>", (await _h.Documents.GetAsync(report.NodeIds["documents:0"]))!.ContentHtml);
        Assert.True(report.Passed, report.ToText());
    }

    [Fact]
    public async Task Cross_references_become_link_lifetimes_B4_7()
    {
        AddScene();
        _file.Concept(0, 1, "Person", 20);
        _file.DocMap(LegacyTable.Concepts, 0, 1, purpose: 6, "Notes", 21);
        _file.CrossReference(0, LegacyTable.Concepts, 0, 30);                    // story text → person
        _file.CrossReference(0, LegacyTable.Concepts, 0, 40, active: false);
        _file.CrossReference(0, LegacyTable.Concepts, 0, 50);
        _file.CrossReference(0, LegacyTable.Concepts, 1, 30, toDocument: true);  // story text → the person's notes
        _file.DocMap(LegacyTable.Concepts, 0, 1, purpose: 6, "Notes", 60, active: false);

        var report = await _h.ImportAsync(_file);
        var story = report.NodeIds["documents:0"];
        var person = report.NodeIds["concepts:0"];
        var notes = report.NodeIds["documents:1"];

        Assert.Equal(new[] { person, notes }.Order(), (await _h.References.GetOutgoingAsync(story, At(35))).Select(r => r.TargetNodeId).Order());
        Assert.Equal([notes], (await _h.References.GetOutgoingAsync(story, At(45))).Select(r => r.TargetNodeId));
        Assert.Equal([person], (await _h.References.GetOutgoingAsync(story)).Select(r => r.TargetNodeId));   // the notes link ended with them
        Assert.Equal(At(60), (await _h.References.GetIncomingAsync(notes, At(59))).Single().ValidTo);
    }

    [Fact]
    public async Task Concept_book_links_become_appears_in_references_F24()
    {
        AddScene();
        _file.Concept(0, 2, "Place", 20);
        _file.ConceptBookLink(0, 0, 30);

        var report = await _h.ImportAsync(_file);

        var link = Assert.Single(await _h.References.GetOutgoingAsync(report.NodeIds["concepts:0"]));
        Assert.Equal(report.NodeIds["books:0"], link.TargetNodeId);
        Assert.Equal(At(30), link.ValidFrom);
        Assert.Equal(1, report.References.Single(r => r.SystemKey == "appearsIn").Live);
    }

    [Fact]
    public async Task Colors_palette_and_protection_come_from_the_file_B3()
    {
        using var file = new LegacyFixture(beCareful: true);
        file.Style("Person", "#123456");
        file.Style("TagCategory1", "#ABCDEF");
        file.Style("Scene", "not a color");
        file.Style("CategoryConceptForeground", "#000000");   // UI chrome: ignored
        file.Series(0, "Series", 10);

        var report = await _h.ImportAsync(file);

        var structure = await _h.Universes.GetStructureRowsAsync(report.UniverseId);
        Assert.Equal("#123456", structure.NodeTypeBySystemKey("person")!.ColorHex);
        Assert.Equal("#ABCDEF", (await _h.Settings.GetPaletteAsync(report.UniverseId))[1].ColorHex);
        Assert.Equal("true", (await _h.Settings.GetSettingsAsync(report.UniverseId))[UniverseSettingKeys.IsProtected]);
        Assert.True(report.IsProtected);
        Assert.Single(report.Warnings, w => w.Contains("appStyles Scene", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Rows_that_cannot_be_placed_are_skipped_with_warnings_W07_7()
    {
        AddScene();
        _file.Book(5, 99, "Under a missing series", 20);
        _file.Chapter(5, 5, "Under the skipped book", 21);
        _file.DocMap(LegacyTable.Chapters, 5, 7, purpose: 3, "Its plan", 22);
        _file.Document(8, "<p>No owner</p>", 23);
        _file.CrossReference(0, LegacyTable.Concepts, 42, 30);

        var report = await _h.ImportAsync(_file);

        Assert.True(report.Passed, report.ToText());
        Assert.DoesNotContain("books:5", report.NodeIds.Keys);
        Assert.DoesNotContain("chapters:5", report.NodeIds.Keys);
        Assert.Equal(5, report.Warnings.Count);
    }

    [Fact]
    public async Task Word_counts_are_checked_against_the_legacy_html_and_trwedit3_statistics_Milestone1()
    {
        AddScene();
        _file.Document(0, "<p>In 1984 and 1985 and 1986 and 1987 it rained.</p>", 40);

        var report = await _h.ImportAsync(_file);

        Assert.True(report.Passed, report.ToText());
        Assert.Equal(new WordTotals(10, 10, 6), report.StoryWords);   // TRWEdit3's statistics skipped the years
        var difference = Assert.Single(report.LegacyDifferences);
        Assert.Equal(("documents:0", 10, 6), (difference.Key, difference.Stored, difference.Legacy));
        Assert.Equal(2, report.RevisionsChecked);
        Assert.Contains("PASSED", report.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unknown_schema_versions_are_refused_W07_3()
    {
        using var file = new LegacyFixture(version: "3.0.0");

        var ex = await Assert.ThrowsAsync<ImportException>(() => _h.ImportAsync(file));
        Assert.Contains("3.0.0", ex.Message, StringComparison.Ordinal);
        Assert.Empty(await _h.Universes.ListAsync());
    }

    [Fact]
    public async Task Files_that_are_not_trwedit3_files_are_refused()
    {
        var folder = Directory.CreateTempSubdirectory("reunion-not-trw3-");
        try
        {
            var text = Path.Combine(folder.FullName, "notes.trw3");
            await File.WriteAllTextAsync(text, "just some text, long enough to have a header");
            await Assert.ThrowsAsync<ImportException>(() => _h.Importer.ImportAsync(text));
            await Assert.ThrowsAsync<ImportException>(() => _h.Importer.ImportAsync(Path.Combine(folder.FullName, "missing.trw3")));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task The_source_file_is_not_changed_or_locked_W07_8()
    {
        AddScene();
        var path = _file.Close();
        var before = await File.ReadAllBytesAsync(path);

        await _h.Importer.ImportAsync(path);

        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        File.Move(path, path + ".moved");   // not held open
    }
}

/// <summary>SQLCipher-encrypted files, as TRWEdit3 wrote them (W-07.4).</summary>
public sealed class EncryptedFileTests : IAsyncLifetime
{
    private const string Password = "correct horse battery staple";
    private readonly LegacyFixture _file = new(Password);
    private ImportHarness _h = null!;

    public async ValueTask InitializeAsync()
    {
        _h = await ImportHarness.CreateAsync();
        _file.Series(0, "Encrypted series", 10);
        _file.Close();
    }

    public async ValueTask DisposeAsync()
    {
        await _h.DisposeAsync();
        _file.Dispose();
    }

    [Fact]
    public async Task The_file_really_is_encrypted()
    {
        var header = (await File.ReadAllBytesAsync(_file.Path))[..16];
        Assert.NotEqual("SQLite format 3\0"u8.ToArray(), header);
    }

    [Fact]
    public async Task Opens_with_its_password()
    {
        var report = await _h.Importer.ImportAsync(_file.Path, Password);

        Assert.True(report.IsEncrypted);
        Assert.Equal("Encrypted series", (await _h.Snapshots.GetNodeAsync(report.NodeIds["series:0"]))!.Name);
    }

    [Fact]
    public async Task A_wrong_or_missing_password_is_a_clear_error()
    {
        var wrong = await Assert.ThrowsAsync<ImportException>(() => _h.Importer.ImportAsync(_file.Path, "wrong"));
        Assert.Contains("password", wrong.Message, StringComparison.OrdinalIgnoreCase);
        var missing = await Assert.ThrowsAsync<ImportException>(() => _h.Importer.ImportAsync(_file.Path));
        Assert.Contains("password", missing.Message, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>TRWEdit3's statistics count, reproduced for the report.</summary>
public sealed class LegacyWordCounterTests
{
    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("<p>One two three</p>", 3)]
    [InlineData("<p>In 1984 it rained</p>", 3)]                 // starts with a digit: not counted
    [InlineData("<p>“Hello,” she said</p>", 2)]       // starts with a quote mark: not counted
    [InlineData("<p>one</p><p>two</p>", 2)]
    public void Counts_like_TRWEdit3_statistics(string? html, int expected) => Assert.Equal(expected, LegacyWordCounter.Count(html));
}
