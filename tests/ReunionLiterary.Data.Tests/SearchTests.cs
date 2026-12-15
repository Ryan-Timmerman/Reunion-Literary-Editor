using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Full-text search (F-60, R-12, A.8): the index is written with the revisions and answers the same on both providers.</summary>
public abstract class SearchTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : SearchTests(SqliteProvider.Instance)
    {
        [Fact]
        public async Task Deleting_a_universe_removes_its_search_rows_A8()
        {
            H.User.IsServerAdmin = true;
            var doomed = await H.CreateClassicAsync("Doomed");
            await SaveDocumentAsync(doomed, "Doomed text", "<p>zebra</p>");
            var kept = await H.CreateClassicAsync("Kept");
            await SaveDocumentAsync(kept, "Kept text", "<p>zebra</p>");

            await H.Universes.DeleteAsync(doomed.Id);

            await using var db = await H.OpenDbAsync();
            Assert.Equal(1, await db.Database.SqlQuery<int>($"SELECT count(*) AS \"Value\" FROM \"SearchDocuments\" WHERE \"Body\" MATCH 'zebra'").SingleAsync());
            Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*) AS \"Value\" FROM \"SearchDocuments\" WHERE \"UniverseId\" = {doomed.Id}").SingleAsync());
            Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*) AS \"Value\" FROM \"SearchNames\" WHERE \"UniverseId\" = {doomed.Id}").SingleAsync());
        }
    }

    public sealed class Postgres(PostgresServer server) : SearchTests(server);

    private static string Html(string text) => $"<p>{text}</p>";

    /// <summary>A topic with a planning document named <paramref name="name"/> holding <paramref name="html"/>; returns the document's node.</summary>
    protected async Task<Guid> SaveDocumentAsync(ClassicUniverse u, string name, string html)
    {
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "A topic");
        var document = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], name);
        var empty = (await H.Documents.GetAsync(document.NodeId))!;
        H.Tick();
        await H.Documents.SaveAsync(empty.RevisionId, html);
        return document.NodeId;
    }

    private Task<SearchResults> SearchAsync(ClassicUniverse u, string text, bool allVersions = false, IReadOnlyCollection<Guid>? types = null) =>
        H.Search.SearchAsync(new SearchRequest(u.Id, text, NodeTypeIds: types, AllVersions: allVersions));

    [Fact]
    public async Task A_saved_document_is_found_by_its_words_with_an_excerpt_F60()
    {
        var u = await H.CreateClassicAsync();
        var node = await SaveDocumentAsync(u, "Notes", Html("The old dragon slept under the mountain."));

        var results = await SearchAsync(u, "dragon");

        var hit = Assert.Single(results.Documents);
        Assert.Equal(node, hit.NodeId);
        Assert.Equal("Notes", hit.NodeName);
        Assert.True(hit.IsLatest);
        Assert.Contains(hit.Excerpt.Parts, p => p.IsMatch && p.Text == "dragon");
    }

    [Fact]
    public async Task Search_matches_word_stems_and_the_start_of_the_last_word_A8()
    {
        var u = await H.CreateClassicAsync();
        await SaveDocumentAsync(u, "Notes", Html("She was walking home through the rain."));

        Assert.Single((await SearchAsync(u, "walked")).Documents); // stemming: walked, walking → walk
        Assert.Single((await SearchAsync(u, "rain hom")).Documents); // the last word is a prefix, as someone types
        Assert.Empty((await SearchAsync(u, "hom rain")).Documents); // only the last one is
    }

    [Fact]
    public async Task Every_word_must_match_in_any_order_F60()
    {
        var u = await H.CreateClassicAsync();
        await SaveDocumentAsync(u, "Both", Html("The castle stood above the dragon."));
        await SaveDocumentAsync(u, "One", Html("Only a dragon."));

        var results = await SearchAsync(u, "castle dragon");

        Assert.Equal(["Both"], results.Documents.Select(h => h.NodeName));
    }

    [Fact]
    public async Task Better_matches_come_first()
    {
        var u = await H.CreateClassicAsync();
        await SaveDocumentAsync(u, "Once", Html("A dragon appeared in a long story about a great many other things."));
        await SaveDocumentAsync(u, "Often", Html("Dragon dragon dragon. The dragon."));

        var results = await SearchAsync(u, "dragon");

        Assert.Equal(["Often", "Once"], results.Documents.Select(h => h.NodeName));
    }

    [Fact]
    public async Task What_someone_types_can_never_break_the_query_A8()
    {
        var u = await H.CreateClassicAsync();
        await SaveDocumentAsync(u, "Notes", Html("Quotes and (brackets) and 'apostrophes' and * stars."));

        foreach (var text in new[] { "\"", "'", "(", ")", "*", ":*", "a & b | !c", "\"unterminated", "NEAR(a b)", "col:val", "--", "'; DROP TABLE \"Nodes\"; --", "   ", "" })
        {
            var results = await SearchAsync(u, text);
            Assert.NotNull(results);
        }

        Assert.Single((await SearchAsync(u, "(brackets)")).Documents); // only the words count
        Assert.Empty((await SearchAsync(u, "   ")).Documents);
    }

    [Fact]
    public async Task Only_the_latest_version_is_searched_unless_all_versions_are_asked_for_F605()
    {
        var u = await H.CreateClassicAsync();
        var node = await SaveDocumentAsync(u, "Notes", Html("The dragon sleeps."));
        var first = (await H.Documents.GetAsync(node))!;
        H.Tick();
        await H.Documents.SaveAsync(first.RevisionId, Html("The castle sleeps."));

        Assert.Empty((await SearchAsync(u, "dragon")).Documents);
        Assert.Single((await SearchAsync(u, "castle")).Documents);

        var old = Assert.Single((await SearchAsync(u, "dragon", allVersions: true)).Documents);
        Assert.False(old.IsLatest);
        Assert.Equal(first.RevisionId, old.RevisionId);
        Assert.Equal(first.ValidFrom, old.ValidFrom);
    }

    [Fact]
    public async Task Deleted_items_are_left_out_unless_all_versions_are_asked_for_F604()
    {
        var u = await H.CreateClassicAsync();
        var doomed = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Dragonlore");
        var document = await H.Nodes.CreateAsync(doomed.NodeId, u.Types["planningDocument"], "Dragon notes");
        var empty = (await H.Documents.GetAsync(document.NodeId))!;
        H.Tick();
        await H.Documents.SaveAsync(empty.RevisionId, Html("Dragon facts."));
        H.Tick();
        await H.Nodes.DeleteAsync(doomed.RevisionId);

        var latest = await SearchAsync(u, "dragon");
        Assert.Empty(latest.Documents);
        Assert.Empty(latest.Names);

        var all = await SearchAsync(u, "dragon", allVersions: true);
        Assert.True(Assert.Single(all.Documents).NodeIsDeleted);
        Assert.True(all.Names.All(h => h.NodeIsDeleted));
        Assert.NotEmpty(all.Names);
    }

    [Fact]
    public async Task Names_and_descriptions_are_searched_and_a_hit_in_either_field_counts_F604()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Aragorn");
        H.Tick();
        await H.Nodes.EditAsync(created.RevisionId, new NodeEdit("Aragorn", "A ranger of the north", Tag.Default));

        var byName = Assert.Single((await SearchAsync(u, "aragorn")).Names);
        var byDescription = Assert.Single((await SearchAsync(u, "ranger")).Names);

        Assert.Equal(created.NodeId, byName.NodeId);
        Assert.Equal(created.NodeId, byDescription.NodeId);
        Assert.Equal("Aragorn", byDescription.NodeName);
        Assert.Contains(byDescription.Excerpt.Parts, p => p.IsMatch && p.Text == "ranger");
        Assert.Empty((await SearchAsync(u, "aragorn")).Documents);
    }

    [Fact]
    public async Task A_renamed_node_is_found_by_its_new_name_and_its_old_one_only_in_all_versions_F605()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Strider");
        H.Tick();
        var renamed = await H.Nodes.EditAsync(created.RevisionId, new NodeEdit("Aragorn", "", Tag.Default));

        Assert.Empty((await SearchAsync(u, "strider")).Names);
        Assert.Equal(renamed.NodeId, Assert.Single((await SearchAsync(u, "aragorn")).Names).NodeId);

        var old = Assert.Single((await SearchAsync(u, "strider", allVersions: true)).Names);
        Assert.False(old.IsLatest);
        Assert.Equal(created.RevisionId, old.RevisionId);
        Assert.Equal("Strider", old.NodeName);
    }

    [Fact]
    public async Task Moving_or_reordering_a_node_keeps_it_searchable_A8()
    {
        var u = await H.CreateClassicAsync();
        var first = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Aragorn");
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Boromir");
        H.Tick();
        await H.Nodes.MoveAsync(first.RevisionId, u.Root); // a new revision with the same name

        var hit = Assert.Single((await SearchAsync(u, "aragorn")).Names);

        Assert.True(hit.IsLatest);
        Assert.Single((await SearchAsync(u, "aragorn", allVersions: true)).Names); // the move isn't a second hit
    }

    [Fact]
    public async Task A_deleted_node_that_is_restored_is_found_again()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Aragorn");
        H.Tick();
        await H.Nodes.DeleteAsync(created.RevisionId);
        Assert.Empty((await SearchAsync(u, "aragorn")).Names);
        H.Tick();
        await H.Nodes.UndeleteAsync(created.NodeId);

        Assert.Single((await SearchAsync(u, "aragorn")).Names);
    }

    [Fact]
    public async Task The_scope_limits_hits_to_node_types_F601()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Dragon Rider");
        await H.Nodes.CreateAsync(u.Root, u.Types["place"], "Dragon Keep");

        var everything = await SearchAsync(u, "dragon");
        var places = await SearchAsync(u, "dragon", types: [u.Types["place"]]);

        Assert.Equal(2, everything.Names.Count);
        Assert.Equal(["Dragon Keep"], places.Names.Select(h => h.NodeName));
        Assert.Equal(1, places.TotalNames);
    }

    [Fact]
    public async Task A_planning_document_counts_for_its_owners_type_and_story_text_for_its_own_F601()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Saga");
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Series outline");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Book");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Chapter");
        var scene = await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Opening");
        var storyText = (await H.Snapshots.GetChildrenAsync(scene.NodeId)).Single(n => n.NodeTypeId == u.Types["storyText"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ada");
        var personNotes = await H.Nodes.CreateAsync(person.NodeId, u.Types["planningDocument"], "Ada notes");
        H.Tick();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(outline.NodeId))!.RevisionId, Html("A dragon in the series."));
        await H.Documents.SaveAsync((await H.Documents.GetAsync(storyText.NodeId))!.RevisionId, Html("A dragon in the scene."));
        await H.Documents.SaveAsync((await H.Documents.GetAsync(personNotes.NodeId))!.RevisionId, Html("A dragon in a person's notes."));

        async Task<string[]> InScopeAsync(string type) =>
            [.. (await SearchAsync(u, "dragon", types: [u.Types[type]])).Documents.Select(h => h.NodeName)];

        Assert.Equal(["Series outline"], await InScopeAsync("series")); // the owner's type, not planningDocument's
        Assert.Equal(["Story Text"], await InScopeAsync("storyText")); // its own type: an edit-button document
        Assert.Equal(["Ada notes"], await InScopeAsync("person"));
        Assert.Empty(await InScopeAsync("scene")); // a scene has no panel documents
        Assert.Equal(3, (await SearchAsync(u, "dragon")).Documents.Count); // no scope: everything
    }

    [Fact]
    public async Task The_names_of_a_planning_document_count_for_its_owners_type_too_F601()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Saga");
        await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Dragon outline");

        var inSeries = await SearchAsync(u, "dragon", types: [u.Types["series"]]);
        var inPerson = await SearchAsync(u, "dragon", types: [u.Types["person"]]);

        Assert.Equal(["Dragon outline"], inSeries.Names.Select(h => h.NodeName));
        Assert.Empty(inPerson.Names);
    }

    [Fact]
    public async Task A_search_can_ask_for_documents_or_names_only()
    {
        var u = await H.CreateClassicAsync();
        await SaveDocumentAsync(u, "Dragon notes", Html("Dragon."));

        var documentsOnly = await H.Search.SearchAsync(new SearchRequest(u.Id, "dragon", IncludeNames: false));
        var namesOnly = await H.Search.SearchAsync(new SearchRequest(u.Id, "dragon", IncludeDocuments: false));

        Assert.Single(documentsOnly.Documents);
        Assert.Empty(documentsOnly.Names);
        Assert.Empty(namesOnly.Documents);
        Assert.Single(namesOnly.Names);
    }

    [Fact]
    public async Task A_search_never_leaves_its_universe_A8()
    {
        var mine = await H.CreateClassicAsync("Mine");
        var other = await H.CreateClassicAsync("Other");
        await SaveDocumentAsync(mine, "Mine", Html("dragon"));
        await SaveDocumentAsync(other, "Other", Html("dragon"));

        Assert.Equal(["Mine"], (await SearchAsync(mine, "dragon")).Documents.Select(h => h.NodeName));
        Assert.Equal(["Other"], (await SearchAsync(other, "dragon")).Documents.Select(h => h.NodeName));
    }

    [Fact]
    public async Task The_universes_own_name_is_not_a_result()
    {
        var u = await H.CreateClassicAsync("Middle Earth");

        Assert.Empty((await SearchAsync(u, "middle")).Names);
    }

    [Fact]
    public async Task Take_limits_each_list_and_the_total_still_counts_every_match()
    {
        var u = await H.CreateClassicAsync();
        for (var i = 0; i < 5; i++)
        {
            await H.Nodes.CreateAsync(u.Root, u.Types["person"], $"Dragon {i}");
        }

        var results = await H.Search.SearchAsync(new SearchRequest(u.Id, "dragon", Take: 2));

        Assert.Equal(2, results.Names.Count);
        Assert.Equal(5, results.TotalNames);
    }

    [Fact]
    public async Task An_imported_universe_is_searchable_at_once_W07()
    {
        H.User.IsServerAdmin = true;
        var t0 = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var import = new HistoryImport(
            "Imported", "", BuiltInTemplates.TrwEdit3Classic.Structure, t0, BuiltInTemplates.TrwEdit3ClassicId,
            [
                new ImportedNode("topic", "topic", "a0", [new ImportedNodeRevision(t0.AddSeconds(1), null, "Wyrms", "", Tag.Default, false)], []),
                new ImportedNode(
                    "doc", "planningDocument", "a0", [new ImportedNodeRevision(t0.AddSeconds(2), "topic", "Notes", "", Tag.Default, false)],
                    [
                        new ImportedDocumentRevision(t0.AddSeconds(3), "<p>An old wyvern.</p>", []),
                        new ImportedDocumentRevision(t0.AddSeconds(9), "<p>A new drake.</p>", []),
                    ]),
            ],
            []);

        var result = await H.Imports.ImportAsync(import);

        var id = result.Universe.Id;
        Assert.Single((await H.Search.SearchAsync(new SearchRequest(id, "wyrms"))).Names);
        Assert.Single((await H.Search.SearchAsync(new SearchRequest(id, "drake"))).Documents);
        Assert.Empty((await H.Search.SearchAsync(new SearchRequest(id, "wyvern"))).Documents);
        Assert.Single((await H.Search.SearchAsync(new SearchRequest(id, "wyvern", AllVersions: true))).Documents);
    }

    [Fact]
    public async Task A_new_universes_own_nodes_are_indexed_in_the_same_transaction_A8()
    {
        // A scene's story text is created with it, so its name is queued alongside the scene's.
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Saga");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Book");
        var chapter = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Chapter");
        await H.Nodes.CreateAsync(chapter.NodeId, u.Types["scene"], "Opening");

        var names = await SearchAsync(u, "story");

        Assert.Contains(names.Names, h => h.NodeName == "Story Text");
    }
}

/// <summary>A universe that doesn't allow search (an encrypted one, F-112.5, A.13 rule 9) writes no index and says why.</summary>
public abstract class SearchUnavailableTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : SearchUnavailableTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : SearchUnavailableTests(server);

    private sealed class NoSearch : IUniverseCapabilities
    {
        public ValueTask<CapabilityResult> CheckAsync(Guid universeId, UniverseCapability capability, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(capability == UniverseCapability.FullTextSearch ? CapabilityResult.Denied("Encrypted universes can't be searched.") : CapabilityResult.Allowed);
    }

    protected override void ConfigureServices(IServiceCollection services) => services.AddSingleton<IUniverseCapabilities, NoSearch>();

    [Fact]
    public async Task Search_says_why_it_is_off_and_finds_nothing_A13()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Aragorn");

        var results = await H.Search.SearchAsync(new SearchRequest(u.Id, "aragorn"));

        Assert.Equal("Encrypted universes can't be searched.", results.UnavailableReason);
        Assert.Empty(results.Names);
        Assert.Empty(results.Documents);
    }
}
