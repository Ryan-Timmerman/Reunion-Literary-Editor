using ReunionLiterary.Data.Services;
using ReunionLiterary.UI.Model;

namespace ReunionLiterary.UI.Tests;

/// <summary>The historical library's rules (F-92, F-103): its address and the name a document had at each save.</summary>
public sealed class LibraryModelTests
{
    private static readonly Guid Universe = Guid.Parse("0190aaaa-bbbb-7ccc-8ddd-eeeeffff0001");

    private static DateTime Utc(int day, int hour) => new(2026, 12, day, hour, 0, 0, DateTimeKind.Utc);

    private static NodeSnapshot Named(string name, DateTime from, Guid node) =>
        new(node, Universe, Guid.NewGuid(), null, name, "", default!, "a", false, Guid.NewGuid(), from, null, Guid.NewGuid());

    [Fact]
    public void Nothing_set_is_a_bare_address_and_what_is_set_round_trips_F103()
    {
        Assert.Equal($"universe/{Universe:D}/library", new LibraryForm("", false, LibrarySort.Recent, null, null).ToUrl(Universe));

        var node = Guid.Parse("0190aaaa-bbbb-7ccc-8ddd-eeeeffff0002");
        var revision = Guid.Parse("0190aaaa-bbbb-7ccc-8ddd-eeeeffff0003");
        var form = new LibraryForm("dragon & co", true, LibrarySort.Name, node, revision);

        var url = form.ToUrl(Universe);

        Assert.Equal($"universe/{Universe:D}/library?q=dragon%20%26%20co&deleted=true&sort=name&node={node:D}&revision={revision:D}", url);
        Assert.Equal(form, LibraryForm.FromQuery("dragon & co", true, "name", node, revision));
    }

    [Fact]
    public void A_revision_without_a_document_is_ignored_and_an_unknown_sort_is_the_default()
    {
        var form = LibraryForm.FromQuery("  ", null, "sideways", null, Guid.NewGuid());

        Assert.Equal("", form.Text);
        Assert.Equal(LibrarySort.Recent, form.Sort);
        Assert.Null(form.RevisionId);
        Assert.Equal($"universe/{Universe:D}/library", form.ToUrl(Universe));
    }

    [Fact]
    public void Choosing_another_document_forgets_the_revision()
    {
        var form = new LibraryForm("", false, LibrarySort.Recent, Guid.NewGuid(), Guid.NewGuid());
        var other = Guid.NewGuid();

        Assert.Null(form.WithDocument(other).RevisionId);
        Assert.Equal(other, form.WithDocument(other).NodeId);
        Assert.Equal(form.NodeId, form.WithRevision(null).NodeId);
    }

    [Fact]
    public void Each_revision_has_the_name_the_document_had_when_it_was_saved_newest_first_F921()
    {
        var node = Guid.NewGuid();
        var history = new[] { Named("Idea", Utc(1, 8), node), Named("Better idea", Utc(3, 8), node) };
        DocumentRevisionInfo Saved(int day, int hour) => new(node, Guid.NewGuid(), 1, Utc(day, hour), null, Guid.NewGuid());
        var saves = new[] { Saved(1, 8), Saved(2, 9), Saved(3, 8), Saved(4, 12) };

        var revisions = DocumentLibraryModel.Revisions(saves, history);

        Assert.Equal([Utc(4, 12), Utc(3, 8), Utc(2, 9), Utc(1, 8)], revisions.Select(r => r.Info.ValidFrom));
        Assert.Equal(["Better idea", "Better idea", "Idea", "Idea"], revisions.Select(r => r.NameThen));
    }

    [Fact]
    public void A_save_before_any_name_is_known_takes_the_earliest_name()
    {
        var node = Guid.NewGuid();
        var revisions = DocumentLibraryModel.Revisions(
            [new DocumentRevisionInfo(node, Guid.NewGuid(), 0, Utc(1, 7), null, Guid.NewGuid())],
            [Named("Idea", Utc(1, 8), node)]);

        Assert.Equal("Idea", Assert.Single(revisions).NameThen);
    }
}
