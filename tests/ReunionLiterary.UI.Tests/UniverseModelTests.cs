using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The view rules (F-110.6, F-110.7, F-13, F-23, F-24) on a real TRWEdit3 Classic universe.</summary>
public sealed class UniverseModelTests : IAsyncLifetime
{
    private LocalApp _app = default!;
    private UniverseSummary _universe = default!;
    private IReadOnlyDictionary<string, Guid> _types = default!;
    private NodeSnapshot _series = default!, _book = default!, _book2 = default!, _chapter = default!, _chapter2 = default!, _scene = default!, _person = default!, _topic = default!;

    public async ValueTask InitializeAsync()
    {
        _app = await LocalApp.CreateAsync();
        (_universe, _types) = await _app.CreateClassicAsync();
        var nodes = _app.Get<NodeService>();
        _series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Series");
        _book = await nodes.CreateAsync(_series.NodeId, _types["book"], "Book 1");
        _book2 = await nodes.CreateAsync(_series.NodeId, _types["book"], "Book 2");
        _chapter = await nodes.CreateAsync(_book.NodeId, _types["chapter"], "Chapter 1");
        _chapter2 = await nodes.CreateAsync(_book.NodeId, _types["chapter"], "Chapter 2");
        _scene = await nodes.CreateAsync(_chapter.NodeId, _types["scene"], "Scene");
        _person = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        _topic = await nodes.CreateAsync(_universe.RootNodeId, _types["topic"], "Idea");
        await nodes.CreateAsync(_universe.RootNodeId, _types["place"], "Harbor");
        await nodes.CreateAsync(_book.NodeId, _types["planningDocument"], "Outline");
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private Task<UniverseModel> ModelAsync() => _app.LoadAsync(_universe.Id);

    private static ViewInfo View(UniverseModel model, string key) => model.View(key)!;

    [Fact]
    public async Task Each_view_shows_its_own_top_level_types_F110_8()
    {
        var model = await ModelAsync();

        Assert.Equal(["textLibrary", "referenceTopics", "scratchpad"], model.Views.Select(v => v.Key));
        Assert.Equal(["series"], model.TopLevelTypes(View(model, "textLibrary")).Select(t => t.Key));
        Assert.Equal(["person", "place", "item", "event", "faction", "concept"], model.TopLevelTypes(View(model, "referenceTopics")).Select(t => t.Key));
        Assert.Equal(["topic"], model.TopLevelTypes(View(model, "scratchpad")).Select(t => t.Key));

        Assert.Equal([_series.NodeId], model.TopLevelNodes(View(model, "textLibrary")).Select(n => n.NodeId));
        Assert.Equal([_person.NodeId], model.TopLevelNodes(View(model, "referenceTopics"), _types["person"]).Select(n => n.NodeId));
        Assert.Equal([_topic.NodeId], model.TopLevelNodes(View(model, "scratchpad")).Select(n => n.NodeId));
    }

    [Fact]
    public async Task Children_appear_by_their_display_F110_7()
    {
        var model = await ModelAsync();
        var book = model.Node(_book.NodeId)!;
        var scene = model.Node(_scene.NodeId)!;

        // A book's chapters are tree children; its planning document is in the documents panel.
        Assert.Equal(["Chapter 1", "Chapter 2"], model.ChildrenShown(book, ChildDisplay.Nested).Select(n => n.Name));
        Assert.Equal(["Outline"], model.ChildrenShown(book, ChildDisplay.DocumentsPanel).Select(n => n.Name));

        // A scene's story text is its Edit-button document (F-10.4), never a tree child.
        Assert.Empty(model.ChildrenShown(scene, ChildDisplay.Nested));
        Assert.Equal(_types["storyText"], Assert.Single(model.ChildrenShown(scene, ChildDisplay.EditButton)).NodeTypeId);
    }

    [Fact]
    public async Task Create_buttons_come_from_the_child_rules_F11()
    {
        var model = await ModelAsync();

        Assert.Equal(["Create Series below"], model.TopLevelChoices(View(model, "textLibrary")).Select(c => c.Label));
        Assert.Equal(["Create Chapter below"], model.ChildChoices(model.Node(_book.NodeId)!, ChildDisplay.Nested).Select(c => c.Label));
        Assert.Equal(["Create New Planning Document"], model.ChildChoices(model.Node(_scene.NodeId)!, ChildDisplay.DocumentsPanel).Select(c => c.Label));

        // A scene has its one story text already (max 1), so there's no room for another.
        Assert.False(model.HasRoomFor(model.Node(_scene.NodeId)!, _types["storyText"]));
        Assert.True(model.HasRoomFor(model.Root, _types["series"]));
    }

    [Fact]
    public async Task Drops_follow_the_structure_F13()
    {
        var model = await ModelAsync();
        var scene = model.Node(_scene.NodeId)!;
        var chapter2 = model.Node(_chapter2.NodeId)!;
        var book = model.Node(_book.NodeId)!;
        var series = model.Node(_series.NodeId)!;

        // Into another chapter: allowed, at the end.
        var into = model.MoveFor(scene, chapter2, DropPosition.Into);
        Assert.Equal(new NodeMove(scene, chapter2.NodeId, NodePosition.Last), into);

        // Next to a chapter would make the scene a child of the book: refused (F-13.3).
        Assert.Null(model.MoveFor(scene, chapter2, DropPosition.After));
        Assert.Null(model.MoveFor(scene, book, DropPosition.Into));

        // A chapter before its sibling: a reorder under the same book.
        Assert.Equal(new NodeMove(chapter2, book.NodeId, NodePosition.Before(_chapter.NodeId)), model.MoveFor(chapter2, model.Node(_chapter.NodeId)!, DropPosition.Before));

        // Never into itself or its own subtree.
        Assert.Null(model.MoveFor(series, book, DropPosition.Into));
        Assert.Null(model.MoveFor(book, book, DropPosition.Into));
    }

    [Fact]
    public async Task A_story_text_cant_move_away_from_its_scene_F14()
    {
        var model = await ModelAsync();
        var storyText = Assert.Single(model.ChildrenShown(model.Node(_scene.NodeId)!, ChildDisplay.EditButton));
        var scene2 = await _app.Get<NodeService>().CreateAsync(_chapter.NodeId, _types["scene"], "Scene 2");
        model = await ModelAsync();

        // The other scene already has its one story text, and this scene must keep one (min 1).
        Assert.False(model.CanMoveInto(storyText, model.Node(scene2.NodeId)!));
        Assert.Empty(model.MoveIntoChoices(storyText));
    }

    [Fact]
    public async Task Move_into_choices_and_neighbours_F13()
    {
        var model = await ModelAsync();
        var scene = model.Node(_scene.NodeId)!;
        var chapter = model.Node(_chapter.NodeId)!;
        var chapter2 = model.Node(_chapter2.NodeId)!;

        // A scene can go into any other chapter, but not its own (it's already there).
        Assert.Equal([_chapter2.NodeId], model.MoveIntoChoices(scene).Select(n => n.NodeId));

        Assert.Equal((null, chapter2), model.Neighbours(chapter));
        Assert.Equal((chapter, null), model.Neighbours(chapter2));

        // Top-level nodes are neighbours only of top-level nodes of the same view.
        var series2 = await _app.Get<NodeService>().CreateAsync(_universe.RootNodeId, _types["series"], "Series 2");
        model = await ModelAsync();
        Assert.Equal((null, model.Node(series2.NodeId)), model.Neighbours(model.Node(_series.NodeId)!));
        Assert.Equal((null, null), model.Neighbours(model.Node(_person.NodeId)!));
    }

    [Fact]
    public async Task The_reference_filter_keeps_nodes_linked_to_a_checked_book_F23()
    {
        var appearsIn = (await _app.Get<UniverseService>().GetStructureRowsAsync(_universe.Id)).ReferenceTypeBySystemKey("appearsIn")!.Id;
        await _app.Get<ReferenceService>().AddAsync(_person.NodeId, _book.NodeId, appearsIn);
        var model = await ModelAsync();
        var view = View(model, "referenceTopics");
        var harbor = model.TopLevelNodes(view, _types["place"]).Single();

        Assert.Equal([_book.NodeId, _book2.NodeId], model.FilterTargets(view).Select(n => n.NodeId));
        Assert.True(model.PassesFilter(view, model.Node(_person.NodeId)!, new HashSet<Guid> { _book.NodeId }));
        Assert.False(model.PassesFilter(view, harbor, new HashSet<Guid> { _book.NodeId }));
        Assert.False(model.PassesFilter(view, model.Node(_person.NodeId)!, new HashSet<Guid> { _book2.NodeId }));
        Assert.True(model.PassesFilter(view, harbor, new HashSet<Guid>())); // nothing checked: no filter
    }

    [Fact]
    public async Task A_deleted_book_drops_out_of_the_filter_F23()
    {
        var model = await ModelAsync();
        var view = View(model, "referenceTopics");
        Assert.Equal([_book2.NodeId], model.LiveFilter(view, [_book2.NodeId]));

        await _app.Get<NodeService>().DeleteAsync(model.Node(_book2.NodeId)!.RevisionId);
        model = await ModelAsync();

        Assert.Empty(model.LiveFilter(view, [_book2.NodeId]));
        Assert.Equal([_book.NodeId], model.LiveFilter(view, [_book.NodeId, _book2.NodeId, Guid.CreateVersion7()]));
    }

    [Fact]
    public async Task Up_and_down_step_over_what_the_filter_hides_F13_F23()
    {
        var nodes = _app.Get<NodeService>();
        var hidden = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Hidden");
        var bob = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Bob");
        var model = await ModelAsync();
        var shown = new HashSet<Guid> { _person.NodeId, bob.NodeId };

        Assert.Equal(model.Node(hidden.NodeId), model.Neighbours(model.Node(bob.NodeId)!).Previous);
        Assert.Equal(model.Node(_person.NodeId), model.Neighbours(model.Node(bob.NodeId)!, n => shown.Contains(n.NodeId)).Previous);
    }

    [Fact]
    public async Task Alphabetical_children_have_no_place_to_drop_into_F13()
    {
        // Classic, but with scenes sorted by name under their chapter.
        var classic = await _app.Get<TemplateService>().GetStructureAsync(BuiltInTemplates.TrwEdit3ClassicId);
        var structure = classic with
        {
            ChildRules = [.. classic.ChildRules.Select(r => r.ParentKey == "chapter" && r.ChildKey == "scene" ? r with { Ordering = ChildOrdering.Alphabetical } : r)],
        };
        var universe = await _app.Get<UniverseService>().CreateAsync("Sorted", structure);
        var types = (await _app.Get<UniverseService>().GetStructureRowsAsync(universe.Id)).NodeTypes.Where(t => t.SystemKey is not null).ToDictionary(t => t.SystemKey!, t => t.Id);
        var nodes = _app.Get<NodeService>();
        var series = await nodes.CreateAsync(universe.RootNodeId, types["series"]);
        var book = await nodes.CreateAsync(series.NodeId, types["book"]);
        var one = await nodes.CreateAsync(book.NodeId, types["chapter"], "One");
        var two = await nodes.CreateAsync(book.NodeId, types["chapter"], "Two");
        var bravo = await nodes.CreateAsync(one.NodeId, types["scene"], "Bravo");
        var alpha = await nodes.CreateAsync(one.NodeId, types["scene"], "Alpha");
        await nodes.CreateAsync(one.NodeId, types["planningDocument"], "Notes"); // manual, and in another display
        var model = await _app.LoadAsync(universe.Id);

        Assert.Equal(["Alpha", "Bravo"], model.ChildrenShown(model.Node(one.NodeId)!, ChildDisplay.Nested).Select(n => n.Name));

        // Next to a sibling under the same parent: nothing would change, so there's no move (Up and Down stay off).
        Assert.Null(model.MoveFor(model.Node(bravo.NodeId)!, model.Node(alpha.NodeId)!, DropPosition.Before));
        Assert.Null(model.MoveFor(model.Node(alpha.NodeId)!, model.Node(bravo.NodeId)!, DropPosition.After));

        // Next to a scene in another chapter: into that chapter.
        var sceneInTwo = await nodes.CreateAsync(two.NodeId, types["scene"], "Charlie");
        model = await _app.LoadAsync(universe.Id);
        Assert.Equal(new NodeMove(model.Node(alpha.NodeId)!, two.NodeId, NodePosition.Last),
            model.MoveFor(model.Node(alpha.NodeId)!, model.Node(sceneInTwo.NodeId)!, DropPosition.Before));
    }

    [Fact]
    public async Task Links_come_from_reference_rules_with_both_types_F24()
    {
        var model = await ModelAsync();

        var fromPerson = Assert.Single(model.LinkKinds(model.Node(_person.NodeId)!));
        Assert.True(fromPerson.IsForward);
        Assert.Equal("Appears in", fromPerson.Label);
        Assert.Equal(["book"], fromPerson.OtherTypes.Select(t => t.Key));

        var fromBook = Assert.Single(model.LinkKinds(model.Node(_book.NodeId)!));
        Assert.False(fromBook.IsForward);
        Assert.Equal("Features", fromBook.Label);
        Assert.Equal(["person", "place", "item", "event", "faction", "concept"], fromBook.OtherTypes.Select(t => t.Key));

        // Cross-references are open-ended document links (Phase 5), so a topic has none here.
        Assert.Empty(model.LinkKinds(model.Node(_topic.NodeId)!));
    }

    [Fact]
    public async Task Views_and_ancestors_place_a_node()
    {
        var model = await ModelAsync();
        var scene = model.Node(_scene.NodeId)!;

        Assert.Equal("textLibrary", model.ViewOf(scene)!.Key);
        Assert.Equal("referenceTopics", model.ViewOf(model.Node(_person.NodeId)!)!.Key);
        Assert.Equal(["Series", "Book 1", "Chapter 1"], model.Ancestors(scene).Select(n => n.Name));
    }

    [Fact]
    public async Task Tags_tint_rows_only_with_a_background_F71()
    {
        var model = await ModelAsync();

        Assert.Null(model.TintCss(Core.Tags.Tag.Default));
        Assert.Equal("#FF000055", model.TintCss(new Core.Tags.Tag(Core.Tags.TagShape.Circle, 0, 0, 1)));
        Assert.Equal("#FF9900", model.PaletteCss(2));
    }

    private async Task<UniverseModel> ReadOnlyModelAsync(ReadOnlyKind kind)
    {
        var loaded = await ModelAsync();
        var nodes = await _app.Get<SnapshotService>().GetUniverseNodesAsync(_universe.Id);
        var palette = await _app.Get<SettingsService>().GetPaletteAsync(_universe.Id);
        return UniverseModel.Create(loaded.Universe, loaded.Structure, nodes, palette, readOnly: new ReadOnlyReason(kind, "Read-only."));
    }

    [Theory]
    [InlineData(ReadOnlyKind.ViewerRole)]
    [InlineData(ReadOnlyKind.ProtectedInTestBuild)]
    public async Task A_read_only_universe_offers_no_create_buttons_and_no_moves_W03_1_F05_5(ReadOnlyKind kind)
    {
        var model = await ReadOnlyModelAsync(kind);

        Assert.False(model.CanWrite);
        Assert.Empty(model.TopLevelChoices(View(model, "textLibrary")));
        Assert.Empty(model.ChildChoices(model.Node(_book.NodeId)!, ChildDisplay.Nested));
        Assert.Empty(model.QuickAddTypes());
        Assert.False(model.CanMoveInto(model.Node(_chapter.NodeId)!, model.Node(_book2.NodeId)!));
    }

    [Theory]
    [InlineData(ReadOnlyKind.ViewerRole)]
    [InlineData(ReadOnlyKind.ProtectedInTestBuild)]
    public async Task A_read_only_universe_still_lists_its_documents_W03_1_F05_5(ReadOnlyKind kind)
    {
        var note = await _app.Get<NodeService>().CreateAsync(_book.NodeId, _types["planningDocument"], "Outline");
        var model = await ReadOnlyModelAsync(kind);

        var section = Assert.Single(model.DocumentSections(model.Node(_book.NodeId)!));
        Assert.Null(section.Create);
        Assert.Contains(note.NodeId, section.Documents.Select(d => d.NodeId));
        Assert.Empty(model.DocumentSections(model.Node(_chapter.NodeId)!)); // nothing to read, and nothing to create
    }

    [Fact]
    public async Task A_writable_universe_has_no_read_only_reason()
    {
        var model = await ModelAsync();

        Assert.True(model.CanWrite);
        Assert.Null(model.ReadOnly);
        Assert.NotEmpty(model.TopLevelChoices(View(model, "textLibrary")));
    }
}
