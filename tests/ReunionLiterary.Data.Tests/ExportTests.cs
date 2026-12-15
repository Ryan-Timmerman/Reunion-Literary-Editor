using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Reading a book's manuscript for export (F-17): the structure comes from manuscript roles, the text from the documents as of a time.</summary>
public abstract class ExportTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ExportTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ExportTests(server);

    [Fact]
    public async Task A_book_becomes_chapters_and_scenes_in_order_with_the_title_and_author_F17()
    {
        var (u, book, _) = await BuildAsync();
        await H.Settings.SetSettingAsync(u.Summary.Id, "ManuscriptAuthorName", "Ada Lovelace");

        var manuscript = await H.Exports.BuildManuscriptAsync(book);

        Assert.Equal("Way of Kings", manuscript.Title);
        Assert.Equal("Ada Lovelace", manuscript.Author);
        Assert.Equal([1, 2], manuscript.Chapters.Select(c => c.Number));
        Assert.Equal(["“It was,” she said."], manuscript.Chapters[0].Sections.Single().Paragraphs.Select(p => p.Text));
        Assert.Equal(["The end"], manuscript.Chapters[1].Sections.Single().Paragraphs.Select(p => p.Text));
        Assert.Equal(6, manuscript.Words);
    }

    [Fact]
    public async Task The_manuscript_can_be_read_as_it_was_F108()
    {
        var (_, book, scene) = await BuildAsync();
        var before = H.Tick();
        H.Tick();
        var text = (await H.Snapshots.GetChildrenAsync(scene)).Single();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(text.NodeId))!.RevisionId, "<p>Changed.</p>");

        var then = await H.Exports.BuildManuscriptAsync(book, before);
        var now = await H.Exports.BuildManuscriptAsync(book);

        Assert.Equal("The end", then.Chapters[1].Sections.Single().Paragraphs.Single().Text);
        Assert.Equal("Changed.", now.Chapters[1].Sections.Single().Paragraphs.Single().Text);
    }

    [Fact]
    public async Task Only_a_manuscript_type_can_be_exported_F17_1()
    {
        var (u, book, scene) = await BuildAsync();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Ann");

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Exports.BuildManuscriptAsync(person.NodeId));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Exports.BuildManuscriptAsync(scene));
        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Exports.BuildManuscriptAsync(Guid.CreateVersion7()));
        Assert.True(await H.Exports.CanExportManuscriptAsync(book));
        Assert.False(await H.Exports.CanExportManuscriptAsync(person.NodeId));
    }

    [Fact]
    public async Task A_deleted_book_isnt_found_but_its_past_can_still_be_read()
    {
        var (_, book, _) = await BuildAsync();
        var before = H.Tick();
        H.Tick();
        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(book))!.RevisionId);

        await AssertFailsAsync(DataErrorCode.NotFound, () => H.Exports.BuildManuscriptAsync(book));
        Assert.Equal(2, (await H.Exports.BuildManuscriptAsync(book, before)).Chapters.Count);
    }

    /// <summary>A book with two chapters, a scene each: <c>"It was," she said.</c> and <c>The end</c>.</summary>
    private async Task<(ClassicUniverse U, Guid Book, Guid SecondScene)> BuildAsync()
    {
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Stormlight");
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"], "Way of Kings");
        var c1 = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "One");
        var c2 = await H.Nodes.CreateAsync(book.NodeId, u.Types["chapter"], "Two");
        var s1 = await H.Nodes.CreateAsync(c1.NodeId, u.Types["scene"], "A");
        var s2 = await H.Nodes.CreateAsync(c2.NodeId, u.Types["scene"], "B");
        await WriteAsync(s1.NodeId, "<p>\"It was,\" she said.</p>");
        await WriteAsync(s2.NodeId, "<p>The end</p>");
        return (u, book.NodeId, s2.NodeId);
    }

    private async Task WriteAsync(Guid scene, string html)
    {
        var text = (await H.Snapshots.GetChildrenAsync(scene)).Single();
        await H.Documents.SaveAsync((await H.Documents.GetAsync(text.NodeId))!.RevisionId, html);
    }
}
