using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Search;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>
/// A.8: both providers index and search the same text (<c>SearchText</c>), so the same words find the same things whichever database is
/// behind it, and the index never makes a save fail. These pin what the databases' own parsers got wrong.
/// </summary>
public abstract class SearchPipelineTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : SearchPipelineTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : SearchPipelineTests(server);

    private async Task<(ClassicUniverse U, Guid Doc)> DocAsync(string html)
    {
        var u = await H.CreateClassicAsync();
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "T");
        var d = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"], "D");
        H.Tick();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(d.NodeId))!.RevisionId, html);
        return (u, d.NodeId);
    }

    [Theory]
    [InlineData("Will opened the door", "will")] // a PostgreSQL English stop word
    [InlineData("just now it was his own", "just now own")] // more of them
    [InlineData("the cat/dog ran", "dog")] // PostgreSQL's parser reads cat/dog as a path
    [InlineData("see Dr.Smith today", "smith")] // ... and Dr.Smith as a host name
    [InlineData("he said &lt;whispers&gt; softly", "whispers")] // ... and <whispers> as a tag
    [InlineData("the café", "cafe")]
    [InlineData("the cafe", "café")]
    [InlineData("the résumé", "résumé")] // a query typed as letters and combining accents
    [InlineData("the résumé", "résumé")] // a document pasted that way
    [InlineData("walking along", "walki")] // the list fills in while typing
    [InlineData("walking along", "walk")]
    [InlineData("walked along", "walking")] // stems: both sides are reduced to "walk"
    [InlineData("two dragons", "dragon")]
    [InlineData("a dragon", "dragons")]
    [InlineData("日本語の文章", "日本語の文章")]
    [InlineData("route 66 and 1984", "1984")]
    public async Task The_same_words_find_the_same_text_on_both_providers_A8(string text, string query)
    {
        var (u, _) = await DocAsync($"<p>{text}</p>");

        var results = await H.Search.SearchAsync(new SearchRequest(u.Id, query));

        Assert.Single(results.Documents);
    }

    [Fact]
    public async Task A_name_that_is_a_stop_word_is_found_A8()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Will");

        Assert.Single((await H.Search.SearchAsync(new SearchRequest(u.Id, "will"))).Names);
    }

    [Fact]
    public async Task A_word_that_is_not_there_finds_nothing_on_both_providers_A8()
    {
        var (u, _) = await DocAsync("<p>walking along the shore</p>");

        Assert.Empty((await H.Search.SearchAsync(new SearchRequest(u.Id, "walkers"))).Documents);
        Assert.Empty((await H.Search.SearchAsync(new SearchRequest(u.Id, "walking beach"))).Documents);
    }

    [Fact]
    public async Task Editing_only_the_tag_is_not_a_second_version_of_the_name_A8()
    {
        var u = await H.CreateClassicAsync();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Aragorn");
        H.Tick();
        await H.Nodes.EditAsync(person.RevisionId, new NodeEdit("Aragorn", "", new Tag(TagShape.Circle, 3, 0, 0)));

        var results = await H.Search.SearchAsync(new SearchRequest(u.Id, "aragorn", AllVersions: true));

        Assert.Single(results.Names);
    }

    [Fact]
    public async Task An_imported_revision_that_repeats_the_text_is_not_a_second_version_A8()
    {
        H.User.IsServerAdmin = true;
        var t0 = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var imported = await H.Imports.ImportAsync(new HistoryImport("I", "", BuiltInTemplates.TrwEdit3Classic.Structure, t0, BuiltInTemplates.TrwEdit3ClassicId,
            [new ImportedNode("topic", "topic", "a0", [
                new ImportedNodeRevision(t0.AddSeconds(1), null, "Wyrms", "", Tag.Default, false),
                new ImportedNodeRevision(t0.AddSeconds(2), null, "Wyrms", "", Tag.Default, true)], [])], []));

        var results = await H.Search.SearchAsync(new SearchRequest(imported.Universe.Id, "wyrms", AllVersions: true));

        Assert.Single(results.Names);
    }

    [Fact]
    public async Task A_few_live_matches_are_found_among_thousands_of_old_revisions_with_the_same_word_A8()
    {
        H.User.IsServerAdmin = true;
        var t0 = new DateTime(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var old = Enumerable.Range(1, 2100).Select(i => new ImportedNodeRevision(t0.AddSeconds(i), null, "Dragon dragon", "", Tag.Default, false))
            .Append(new ImportedNodeRevision(t0.AddSeconds(5000), null, "Other", "", Tag.Default, false)).ToList();
        var imported = await H.Imports.ImportAsync(new HistoryImport("I", "", BuiltInTemplates.TrwEdit3Classic.Structure, t0, BuiltInTemplates.TrwEdit3ClassicId,
            [new ImportedNode("a", "topic", "a0", old, []),
             new ImportedNode("b", "topic", "a1", [new ImportedNodeRevision(t0.AddSeconds(6000), null, "A long name that mentions one dragon only", "", Tag.Default, false)], [])], []));

        var latest = await H.Search.SearchAsync(new SearchRequest(imported.Universe.Id, "dragon"));

        Assert.Equal(1, latest.TotalNames); // the best 2,000 by rank are all old text of node "a", which is now called "Other"
        Assert.Contains("one dragon only", latest.Names.Single().NodeName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saving_text_whose_index_row_would_be_huge_still_saves_and_is_searchable_A8()
    {
        var (u, doc) = await DocAsync("<p>x</p>");
        H.Tick();
        var random = new Random(1);
        var text = new System.Text.StringBuilder();
        while (text.Length < 399_000)
        {
            for (var k = 0; k < 12; k++)
            {
                text.Append((char)(0x4e00 + random.Next(20000))); // a run of 12 characters is one word: nothing repeats
            }

            text.Append('。');
        }

        var saved = await H.Documents.SaveAsync((await H.Documents.GetAsync(doc))!.RevisionId, $"<p>{text}</p>");

        Assert.Equal(saved.RevisionId, (await H.Documents.GetAsync(doc))!.RevisionId);
        Assert.NotEmpty((await H.Search.SearchAsync(new SearchRequest(u.Id, text.ToString(0, 12)))).Documents);
    }

    [Fact]
    public async Task Text_with_an_emoji_at_the_index_limit_still_saves_A8()
    {
        var (_, doc) = await DocAsync("<p>x</p>");
        H.Tick();
        var text = string.Concat(Enumerable.Repeat("abcd ", 79_999)) + "abcd\U0001F409 end";

        var saved = await H.Documents.SaveAsync((await H.Documents.GetAsync(doc))!.RevisionId, $"<p>{text}</p>");

        Assert.Equal(saved.RevisionId, (await H.Documents.GetAsync(doc))!.RevisionId);
    }

    [Fact]
    public async Task A_universe_whose_index_was_written_by_an_older_pipeline_is_rebuilt_at_start_up_A8()
    {
        var (u, doc) = await DocAsync("<p>Will opened the café door</p>");
        await using (var db = await H.OpenDbAsync())
        {
            db.RunAsSchemaOwner = true;
            await db.Universes.Where(x => x.Id == u.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SearchIndexVersion, 0));
            await db.ClearSearchIndexAsync(u.Id, default); // what the old index would have missed is simply not there
        }

        Assert.Empty((await H.Search.SearchAsync(new SearchRequest(u.Id, "cafe"))).Documents);

        var rebuilt = await H.Get<SearchIndexService>().RebuildStaleAsync();

        Assert.True(rebuilt >= 1);
        Assert.Equal(doc, (await H.Search.SearchAsync(new SearchRequest(u.Id, "cafe"))).Documents.Single().NodeId);
        Assert.Single((await H.Search.SearchAsync(new SearchRequest(u.Id, "will"))).Documents);
        Assert.Equal(0, await H.Get<SearchIndexService>().RebuildStaleAsync()); // once is enough
    }

    [Fact]
    public async Task Rebuilding_indexes_only_the_revisions_that_changed_the_text_and_every_document_save_A8()
    {
        var u = await H.CreateClassicAsync();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Aragorn");
        H.Tick();
        var tagged = await H.Nodes.EditAsync(person.RevisionId, new NodeEdit("Aragorn", "", new Tag(TagShape.Circle, 3, 0, 0)));
        H.Tick();
        await H.Nodes.EditAsync(tagged.RevisionId, new NodeEdit("Strider", "", new Tag(TagShape.Circle, 3, 0, 0)));
        await using (var db = await H.OpenDbAsync())
        {
            db.RunAsSchemaOwner = true;
            await db.Universes.Where(x => x.Id == u.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.SearchIndexVersion, 0));
        }

        await H.Get<SearchIndexService>().RebuildStaleAsync();

        var aragorn = await H.Search.SearchAsync(new SearchRequest(u.Id, "aragorn", AllVersions: true));
        Assert.Single(aragorn.Names); // created once; the tag edit repeated the name
        Assert.False(aragorn.Names.Single().IsLatest); // and it is now called Strider
        Assert.Single((await H.Search.SearchAsync(new SearchRequest(u.Id, "strider"))).Names);
    }
}
