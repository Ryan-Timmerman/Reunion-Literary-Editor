using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;
using ReunionLiterary.UI.Services;
using ReunionLiterary.UI.Tests.Infrastructure;

namespace ReunionLiterary.UI.Tests;

/// <summary>The document rules in <see cref="UniverseModel"/> (F-25, F-40, F-48, F-50, F-51) on a real TRWEdit3 Classic universe.</summary>
public sealed class DocumentModelTests : IAsyncLifetime
{
    private LocalApp _app = default!;
    private UniverseSummary _universe = default!;
    private IReadOnlyDictionary<string, Guid> _types = default!;
    private NodeSnapshot _series = default!, _book = default!, _chapter = default!, _scene = default!, _person = default!, _outline = default!, _storyText = default!;

    public async ValueTask InitializeAsync()
    {
        _app = await LocalApp.CreateAsync();
        (_universe, _types) = await _app.CreateClassicAsync();
        var nodes = _app.Get<NodeService>();
        _series = await nodes.CreateAsync(_universe.RootNodeId, _types["series"], "Stormlight");
        _book = await nodes.CreateAsync(_series.NodeId, _types["book"], "Book 1");
        _chapter = await nodes.CreateAsync(_book.NodeId, _types["chapter"], "Chapter 1");
        _scene = await nodes.CreateAsync(_chapter.NodeId, _types["scene"], "Opening");
        _person = await nodes.CreateAsync(_universe.RootNodeId, _types["person"], "Ada");
        _outline = await nodes.CreateAsync(_series.NodeId, _types["planningDocument"], "Outline");
        _storyText = (await _app.LoadAsync(_universe.Id)).Children(_scene.NodeId).Single(n => n.NodeTypeId == _types["storyText"]);
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    private Task<UniverseModel> ModelAsync() => _app.LoadAsync(_universe.Id);

    [Fact]
    public async Task Only_nodes_whose_type_has_a_document_are_documents_F40()
    {
        var model = await ModelAsync();

        Assert.True(model.IsDocument(model.Node(_outline.NodeId)!));
        Assert.True(model.IsDocument(model.Node(_storyText.NodeId)!));
        Assert.False(model.IsDocument(model.Node(_person.NodeId)!));
        Assert.False(model.IsDocument(model.Node(_scene.NodeId)!));
        Assert.Equal(new[] { _outline.NodeId, _storyText.NodeId }.Order(), model.Documents().Select(d => d.NodeId).Order());
    }

    [Fact]
    public async Task A_documents_display_name_starts_with_its_owner_F48_2()
    {
        var model = await ModelAsync();

        Assert.Equal("Series Stormlight - Outline", model.DisplayName(model.Node(_outline.NodeId)!));
        Assert.Equal("Person Ada", model.DisplayName(model.Node(_person.NodeId)!));
    }

    [Fact]
    public async Task Search_needs_every_word_ignores_case_and_puts_prefix_matches_first_F48_1()
    {
        var model = await ModelAsync();
        var all = model.Documents();

        Assert.Equal([_outline.NodeId], model.Search("stormlight OUTLINE", all, 10).Matches.Select(n => n.NodeId));
        Assert.Empty(model.Search("stormlight nothing", all, 10).Matches);

        // "s" is in both "Person Ada" and "Series Stormlight - Outline", and starts only the second: that one leads
        // although the first came first in the input.
        var pair = new[] { model.Node(_person.NodeId)!, model.Node(_outline.NodeId)! };
        var (matches, total) = model.Search("s", pair, 10);
        Assert.Equal(2, total);
        Assert.Equal([_outline.NodeId, _person.NodeId], matches.Select(n => n.NodeId));
    }

    [Fact]
    public async Task Search_returns_the_first_max_and_the_total_F104_1()
    {
        var model = await ModelAsync();
        var nodes = model.ReferenceTargets(model.Node(_outline.NodeId)!);

        var (matches, total) = model.Search(null, nodes, 2);

        Assert.Equal(2, matches.Count);
        Assert.Equal(nodes.Count, total);
        Assert.True(total > 2);
        Assert.Throws<ArgumentOutOfRangeException>(() => model.Search("x", nodes, 0));
    }

    [Fact]
    public async Task A_document_may_reference_anything_but_itself_and_the_root_F50_3()
    {
        var model = await ModelAsync();
        var outline = model.Node(_outline.NodeId)!;

        var targets = model.ReferenceTargets(outline);

        Assert.DoesNotContain(targets, n => n.NodeId == outline.NodeId);
        Assert.DoesNotContain(targets, n => n.NodeId == model.Root.NodeId);
        Assert.Contains(targets, n => n.NodeId == _person.NodeId);
        Assert.Contains(targets, n => n.NodeId == _scene.NodeId);
    }

    [Fact]
    public async Task Documents_use_the_open_ended_reference_type_F50()
    {
        var model = await ModelAsync();

        Assert.Equal("crossReference", model.DocumentReferenceType(model.Node(_outline.NodeId)!)?.SystemKey);
        Assert.Equal("crossReference", model.DocumentReferenceType(model.Node(_storyText.NodeId)!)?.SystemKey);
    }

    [Fact]
    public async Task Quick_add_offers_the_reference_topic_types_F25_2()
    {
        var model = await ModelAsync();

        Assert.Equal(["person", "place", "item", "event", "faction", "concept"], model.QuickAddTypes().Select(t => t.Key));
    }

    [Fact]
    public async Task Quick_add_finds_a_duplicate_name_within_a_type_ignoring_case_F25_3()
    {
        var model = await ModelAsync();

        Assert.True(model.HasTopLevelName(_types["person"], " ADA "));
        Assert.False(model.HasTopLevelName(_types["place"], "Ada"));
        Assert.False(model.HasTopLevelName(_types["person"], "Grace"));
    }

    [Fact]
    public async Task The_breadcrumb_runs_from_the_top_down_with_the_view_that_lists_each_step()
    {
        var model = await ModelAsync();

        var crumbs = model.Breadcrumb(model.Node(_storyText.NodeId)!);

        Assert.Equal(["Stormlight", "Book 1", "Chapter 1", "Opening"], crumbs.Select(c => c.Node.Name));
        Assert.Equal(["Series", "Book", "Chapter", "Scene"], crumbs.Select(c => c.TypeName));
        Assert.Equal("textLibrary", crumbs[0].View?.Key);
    }

    [Fact]
    public void A_document_and_its_history_have_their_own_urls_F42()
    {
        var universe = Guid.Parse("01a27503-fa8b-7031-8e83-f8d98fdb89d0");
        var node = Guid.Parse("01a27504-31c8-7ca5-a056-e99d7daff6a6");
        var revision = Guid.Parse("01a27504-7c31-74b2-933e-d41d38182873");

        Assert.Equal($"universe/{universe:D}/document/{node:D}", DocumentUrls.Document(universe, node));
        Assert.Equal($"universe/{universe:D}/document/{node:D}/history", DocumentUrls.History(universe, node));
        Assert.Equal($"universe/{universe:D}/document/{node:D}/history?revision={revision:D}", DocumentUrls.History(universe, node, revision));
    }
}

/// <summary>The history diff (F-47.3): words added, removed and unchanged, as encoded markup.</summary>
public sealed class RevisionDiffTests
{
    [Fact]
    public void Added_words_are_counted_and_marked_F47_3()
    {
        var diff = RevisionDiff.Between("The wind howled", "The wind howled and he ran.");

        Assert.Equal(3, diff.Unchanged);
        Assert.Equal(3, diff.Added);
        Assert.Equal(0, diff.Removed);
        Assert.Contains("<ins>", diff.Html, StringComparison.Ordinal);
        Assert.DoesNotContain("<del>", diff.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void Removed_words_are_counted_and_marked_F47_3()
    {
        var diff = RevisionDiff.Between("One two three four", "One four");

        Assert.Equal(2, diff.Unchanged);
        Assert.Equal(0, diff.Added);
        Assert.Equal(2, diff.Removed);
        Assert.Contains("<del>", diff.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void Identical_text_is_empty()
    {
        var diff = RevisionDiff.Between("Same words here", "Same words here");

        Assert.True(diff.IsEmpty);
        Assert.Equal(3, diff.Unchanged);
    }

    [Fact]
    public void A_first_revision_is_all_added()
    {
        var diff = RevisionDiff.Between("", "Hello brave world");

        Assert.Equal((0, 3, 0), (diff.Unchanged, diff.Added, diff.Removed));
        Assert.Equal(1.0, diff.Shares.Added, 5);
    }

    [Fact]
    public void Text_is_encoded_so_markup_in_a_document_cannot_run()
    {
        var diff = RevisionDiff.Between("a", "a <script>alert(1)</script>");

        Assert.DoesNotContain("<script>", diff.Html, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", diff.Html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_shares_of_nothing_are_all_zero()
    {
        var diff = RevisionDiff.Between("", "");

        Assert.Equal((0.0, 0.0, 0.0), diff.Shares);
    }
}
