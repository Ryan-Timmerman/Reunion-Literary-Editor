using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The search page's state and its address (F-60.1, F-103), and the scope checkboxes the structure gives (F-60.1).</summary>
public sealed class SearchFormTests : IAsyncLifetime
{
    private static readonly Guid Universe = Guid.Parse("0190aaaa-bbbb-7ccc-8ddd-eeeeffff0001");

    private LocalApp _app = default!;
    private UniverseSummary _universe = default!;
    private IReadOnlyDictionary<string, Guid> _types = default!;

    public async ValueTask InitializeAsync()
    {
        _app = await LocalApp.CreateAsync();
        (_universe, _types) = await _app.CreateClassicAsync();
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public void A_plain_search_is_just_the_text_in_the_address()
    {
        var form = new SearchForm { Text = "dragon" };

        Assert.Equal($"universe/{Universe:D}/search?q=dragon", form.ToUrl(Universe));
        Assert.Equal($"universe/{Universe:D}/search", new SearchForm().ToUrl(Universe));
    }

    [Fact]
    public void Only_what_differs_from_the_defaults_is_written()
    {
        var form = new SearchForm { Text = "old dragon", AllVersions = true, IncludeNames = false };
        form.SetType("scene", true);
        form.SetType("book", true);

        Assert.Equal($"universe/{Universe:D}/search?q=old%20dragon&scope=book,scene&all=true&names=false", form.ToUrl(Universe));
    }

    [Fact]
    public void The_address_round_trips()
    {
        var form = SearchForm.FromQuery("café & crème", "storyText,series", allVersions: true, documents: false, names: true);

        Assert.Equal("café & crème", form.Text);
        Assert.Equal(["series", "storyText"], form.TypeKeys.Order(StringComparer.Ordinal));
        Assert.True(form.AllVersions);
        Assert.False(form.IncludeDocuments);
        Assert.True(form.IncludeNames);
        var again = SearchForm.FromQuery(
            Uri.UnescapeDataString(form.ToUrl(Universe).Split("q=")[1].Split('&')[0]), "storyText,series", true, false, true);
        Assert.Equal(form.ToUrl(Universe), again.ToUrl(Universe));
    }

    [Fact]
    public void A_missing_flag_is_its_default_and_stray_commas_are_ignored()
    {
        var form = SearchForm.FromQuery(null, " , scene ,, ", null, null, null);

        Assert.Equal("", form.Text);
        Assert.True(form.IncludeDocuments);
        Assert.True(form.IncludeNames);
        Assert.False(form.AllVersions);
        Assert.Equal(["scene"], form.TypeKeys);
    }

    [Fact]
    public async Task The_request_carries_the_words_flags_and_scope_as_type_ids()
    {
        var model = await _app.LoadAsync(_universe.Id);
        var form = new SearchForm { Text = "dragon", AllVersions = true, IncludeDocuments = false };
        form.SetType("scene", true);

        var request = form.ToRequest(model, take: 25)!;

        Assert.Equal(_universe.Id, request.UniverseId);
        Assert.Equal("dragon", request.Text);
        Assert.True(request.AllVersions);
        Assert.False(request.IncludeDocuments);
        Assert.True(request.IncludeNames);
        Assert.Equal([_types["scene"]], request.NodeTypeIds);
        Assert.Equal(25, request.Take);
    }

    [Theory]
    [InlineData("", true, true)]
    [InlineData("   ", true, true)]
    [InlineData("()*&", true, true)] // no words
    [InlineData("dragon", false, false)] // nowhere to look
    public async Task There_is_nothing_to_ask_without_words_or_a_list(string text, bool documents, bool names)
    {
        var model = await _app.LoadAsync(_universe.Id);

        Assert.Null(new SearchForm { Text = text, IncludeDocuments = documents, IncludeNames = names }.ToRequest(model));
    }

    [Fact]
    public async Task A_scope_key_this_universe_hasnt_is_dropped_and_reported()
    {
        var model = await _app.LoadAsync(_universe.Id);
        var form = new SearchForm { Text = "dragon" };
        form.SetType("scene", true);
        form.SetType("no-such-type", true);

        Assert.Equal(["no-such-type"], form.UnknownScopeKeys(model));
        Assert.Equal([_types["scene"]], form.ToRequest(model)!.NodeTypeIds);

        var onlyUnknown = new SearchForm { Text = "dragon" };
        onlyUnknown.SetType("gone", true);
        Assert.Null(onlyUnknown.ToRequest(model)!.NodeTypeIds); // nothing left to limit it, so everywhere
    }

    [Fact]
    public async Task The_scope_checkboxes_come_from_the_structure_grouped_by_view_F601()
    {
        var model = await _app.LoadAsync(_universe.Id);

        var groups = model.SearchScope();

        Assert.Equal(["Text Library", "Reference Topics", "Scratchpad"], groups.Select(g => g.Title));
        Assert.Equal(["series", "book", "chapter", "scene", "storyText"], groups[0].Types.Select(t => t.SystemKey));
        Assert.Equal(["person", "place", "item", "event", "faction", "concept"], groups[1].Types.Select(t => t.SystemKey));
        Assert.Equal(["topic"], groups[2].Types.Select(t => t.SystemKey));
    }

    [Fact]
    public async Task A_planning_document_and_the_universe_itself_are_not_offered_as_scope()
    {
        var model = await _app.LoadAsync(_universe.Id);

        var offered = model.SearchScope().SelectMany(g => g.Types).Select(t => t.SystemKey).ToList();

        Assert.DoesNotContain("planningDocument", offered); // it counts for its owner's type
        Assert.DoesNotContain("universe", offered);
    }

    [Fact]
    public async Task A_node_url_opens_its_view_with_it_selected()
    {
        var nodes = _app.Get<NodeService>();
        var person = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        var series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Saga");
        var model = await _app.LoadAsync(_universe.Id);

        Assert.Equal($"universe/{_universe.Id:D}/view/referenceTopics?type=person&node={person.NodeId:D}", model.NodeUrl(model.Node(person.NodeId)!));
        Assert.Equal($"universe/{_universe.Id:D}/view/textLibrary?node={series.NodeId:D}", model.NodeUrl(model.Node(series.NodeId)!));
    }
    [Fact]
    public async Task A_hits_path_runs_from_its_view_through_its_ancestors_F602()
    {
        var nodes = _app.Get<NodeService>();
        var series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        var book = await nodes.CreateAsync(series.NodeId, _types["book"], "Oathbringer");
        var chapter = await nodes.CreateAsync(book.NodeId, _types["chapter"], "Prologue");
        var scene = await nodes.CreateAsync(chapter.NodeId, _types["scene"], "The Wall");
        var outline = await nodes.CreateAsync(series.NodeId, _types["planningDocument"], "Outline");
        var topic = await nodes.CreateAsync(_universe.RootNodeId, _types["topic"], "Loose ends");
        var model = await _app.LoadAsync(_universe.Id);

        var scenePath = model.SearchPath(scene.NodeId);
        Assert.Equal(["Text Library", "Stormlight", "Oathbringer", "Prologue"], scenePath.Select(s => s.Name));
        Assert.Equal([null, "Series", "Book", "Chapter"], scenePath.Select(s => s.TypeName));
        Assert.Equal($"universe/{_universe.Id:D}/view/textLibrary", scenePath[0].Url);
        Assert.Equal(model.NodeUrl(model.Node(book.NodeId)!), scenePath[2].Url);

        // A planning document ends at its owner; a scratchpad topic is just "in the Scratchpad".
        Assert.Equal(["Text Library", "Stormlight"], model.SearchPath(outline.NodeId).Select(s => s.Name));
        Assert.Equal(["Scratchpad"], model.SearchPath(topic.NodeId).Select(s => s.Name));
    }

    [Fact]
    public async Task A_node_that_is_not_in_the_live_tree_has_no_path_F605()
    {
        var model = await _app.LoadAsync(_universe.Id);

        Assert.Empty(model.SearchPath(Guid.CreateVersion7()));
    }
}
