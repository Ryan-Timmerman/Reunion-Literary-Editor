using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Entities;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>A.4 "Create universe", A.9, A.12: creating universes from structures and reading them back.</summary>
public abstract class UniverseTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : UniverseTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : UniverseTests(server);

    [Fact]
    public async Task Classic_template_materializes_every_part_of_the_structure_A9()
    {
        var u = await H.CreateClassicAsync("Reunion");

        await using var db = await H.OpenDbAsync();
        Assert.Equal(3, await db.UniverseViews.CountAsync(v => v.UniverseId == u.Id));
        Assert.Equal(14, await db.NodeTypes.CountAsync(t => t.UniverseId == u.Id));
        Assert.Equal(23, await db.NodeTypeChildRules.CountAsync(r => r.UniverseId == u.Id));
        Assert.Equal(2, await db.ReferenceTypes.CountAsync(r => r.UniverseId == u.Id));
        Assert.Equal(10, await db.TagPalette.CountAsync(p => p.UniverseId == u.Id));
        Assert.Equal(6, await db.UniverseSettings.CountAsync(s => s.UniverseId == u.Id));

        var universe = await db.Universes.SingleAsync(x => x.Id == u.Id);
        Assert.Equal(H.UserId, universe.OwnerUserId);
        Assert.Equal(BuiltInTemplates.TrwEdit3ClassicId, universe.CreatedFromTemplateId);

        var root = await H.Snapshots.GetNodeAsync(u.Root);
        Assert.NotNull(root);
        Assert.Equal("Reunion", root.Name);
        Assert.Equal("A universe for tests", root.Description);
        Assert.Null(root.ParentNodeId);
        Assert.Equal(u.Types["universe"], root.NodeTypeId);
    }

    [Fact]
    public async Task Structure_read_back_equals_the_template_A12()
    {
        var u = await H.CreateClassicAsync();

        var structure = await H.Universes.GetStructureAsync(u.Id);

        Assert.Equal(StructureComparison.Normalize(BuiltInTemplates.TrwEdit3Classic.Structure), StructureComparison.Normalize(structure));
    }

    [Fact]
    public async Task Blank_template_creates_a_universe_with_only_a_root()
    {
        var summary = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Empty");

        Assert.Empty(await H.Snapshots.GetChildrenAsync(summary.RootNodeId));
        Assert.Equal(StructureComparison.Normalize(BuiltInTemplates.Blank.Structure), StructureComparison.Normalize(await H.Universes.GetStructureAsync(summary.Id)));
    }

    [Fact]
    public async Task A_universe_can_copy_another_universes_structure_but_not_its_content_F110()
    {
        var source = await H.CreateClassicAsync("Source");
        await H.Nodes.CreateAsync(source.Root, source.Types["series"], "Series One");

        var copy = await H.Universes.CreateFromUniverseAsync(source.Id, "Copy");

        Assert.Empty(await H.Snapshots.GetChildrenAsync(copy.RootNodeId));
        Assert.Equal(StructureComparison.Normalize(await H.Universes.GetStructureAsync(source.Id)), StructureComparison.Normalize(await H.Universes.GetStructureAsync(copy.Id)));
        await using var db = await H.OpenDbAsync();
        Assert.Equal(source.Id, (await db.Universes.SingleAsync(x => x.Id == copy.Id)).CreatedFromUniverseId);
    }

    [Fact]
    public async Task An_invalid_structure_is_refused_and_nothing_is_written()
    {
        var invalid = BuiltInTemplates.Blank.Structure with { TagPalette = ["#FFFFFF"] };

        await AssertFailsAsync(DataErrorCode.InvalidStructure, () => H.Universes.CreateAsync("Bad", invalid));

        await using var db = await H.OpenDbAsync();
        Assert.Equal(0, await db.Universes.CountAsync());
    }

    [Fact]
    public async Task Universes_are_listed_by_name()
    {
        await H.CreateClassicAsync("beta");
        await H.CreateClassicAsync("Alpha");

        var names = (await H.Universes.ListAsync()).Select(u => u.Name);

        Assert.Equal(["Alpha", "beta"], names);
    }

    [Fact]
    public async Task An_archived_universe_leaves_the_list_and_can_come_back_A4()
    {
        var kept = await H.CreateClassicAsync("Kept");
        var old = await H.CreateClassicAsync("Old");
        H.Tick();

        await H.Universes.ArchiveAsync(old.Id);
        await H.Universes.ArchiveAsync(old.Id); // archiving twice changes nothing

        Assert.Equal([kept.Id], (await H.Universes.ListAsync()).Select(u => u.Id));
        var archived = Assert.Single(await H.Universes.ListAsync(includeArchived: true), u => u.Id == old.Id);
        Assert.Equal(H.Now, archived.ArchivedAt);
        Assert.True((await H.Universes.GetAsync(old.Id)).IsArchived);

        await H.Universes.UnarchiveAsync(old.Id);

        Assert.Equal(2, (await H.Universes.ListAsync()).Count);
        Assert.False((await H.Universes.GetAsync(old.Id)).IsArchived);
    }

    [Fact]
    public async Task Only_a_server_admin_can_delete_a_universe_A4()
    {
        var u = await H.CreateClassicAsync();

        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Universes.DeleteAsync(u.Id));
        Assert.Single(await H.Universes.ListAsync());
    }

    [Fact]
    public async Task Deleting_a_universe_removes_all_its_rows_and_nothing_else_A4()
    {
        var doomed = await H.CreateClassicAsync("Doomed");
        var kept = await H.CreateClassicAsync("Kept");
        foreach (var u in new[] { doomed, kept })
        {
            var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
            var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
            var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
            await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
            var document = await H.Nodes.CreateAsync(person.NodeId, u.Types["planningDocument"]);
            var saved = await H.Documents.SaveAsync((await H.Documents.GetAsync(document.NodeId))!.RevisionId, "<p>Words</p>");
            await H.Documents.LabelAsync(saved.RevisionId, "Label");
            await H.Documents.AutoSaveAsync(saved.RevisionId, "<p>Draft</p>");
            await H.Nodes.DeleteAsync(book.RevisionId);
        }

        await using (var db = await H.OpenDbAsync())
        {
            db.UserPreferences.Add(new UserPreference { Id = Guid.CreateVersion7(), UserId = H.UserId, Key = "LastUniverseId", Value = doomed.Id.ToString("D"), UpdatedAt = H.Now });
            db.UserPreferences.Add(new UserPreference { Id = Guid.CreateVersion7(), UserId = H.UserId, Key = $"BookFilter:{doomed.Id:D}", Value = "[]", UpdatedAt = H.Now });
            db.UserPreferences.Add(new UserPreference { Id = Guid.CreateVersion7(), UserId = H.UserId, Key = "UiTheme", Value = "dark", UpdatedAt = H.Now });
            db.UserPreferences.Add(new UserPreference { Id = Guid.CreateVersion7(), UserId = H.UserId, Key = PreferenceKeys.LastView(doomed.Id), Value = "textLibrary", UpdatedAt = H.Now });
            db.UserPreferences.Add(new UserPreference { Id = Guid.CreateVersion7(), UserId = H.UserId, Key = PreferenceKeys.LastSelection(doomed.Id, "textLibrary"), Value = Guid.Empty.ToString("D"), UpdatedAt = H.Now });
            db.UserPreferences.Add(new UserPreference { Id = Guid.CreateVersion7(), UserId = H.UserId, Key = PreferenceKeys.LastSelection(doomed.Id, "scratchpad"), Value = Guid.Empty.ToString("D"), UpdatedAt = H.Now });
            await db.SaveChangesAsync();
        }

        H.User.IsServerAdmin = true;
        await H.Universes.DeleteAsync(doomed.Id);

        await using (var db = await H.OpenDbAsync())
        {
            Assert.Equal(0, await RowsInAsync(db, doomed.Id));
            Assert.False(await db.Universes.AnyAsync(x => x.Id == doomed.Id));
            Assert.True(await RowsInAsync(db, kept.Id) > 0);
            Assert.Equal(["UiTheme"], await db.UserPreferences.Select(p => p.Key).ToListAsync());
        }

        Assert.Equal([kept.Id], (await H.Universes.ListAsync()).Select(u => u.Id));
        Assert.Equal(4, (await H.Snapshots.GetUniverseNodesAsync(kept.Id)).Count);
    }

    private static async Task<int> RowsInAsync(ReunionDbContext db, Guid universeId) =>
        await db.Nodes.CountAsync(x => x.UniverseId == universeId)
        + await db.NodeRevisions.CountAsync(x => x.UniverseId == universeId)
        + await db.DocumentRevisions.CountAsync(x => x.UniverseId == universeId)
        + await db.DocumentVersionTags.CountAsync(x => x.UniverseId == universeId)
        + await db.DocumentAutoSaves.CountAsync(x => x.UniverseId == universeId)
        + await db.NodeReferences.CountAsync(x => x.UniverseId == universeId)
        + await db.UniverseSettings.CountAsync(x => x.UniverseId == universeId)
        + await db.TagPalette.CountAsync(x => x.UniverseId == universeId)
        + await db.UniverseViews.CountAsync(x => x.UniverseId == universeId)
        + await db.NodeTypes.CountAsync(x => x.UniverseId == universeId)
        + await db.NodeTypeChildRules.CountAsync(x => x.UniverseId == universeId)
        + await db.ReferenceTypes.CountAsync(x => x.UniverseId == universeId)
        + await db.ReferenceTypeRules.CountAsync(x => x.UniverseId == universeId);

    [Fact]
    public async Task Built_in_templates_are_written_once_and_refreshed_when_changed()
    {
        Assert.Equal(0, await H.Templates.RefreshBuiltInsAsync());

        await using (var db = await H.OpenDbAsync())
        {
            var row = await db.UniverseTemplates.SingleAsync(t => t.Id == BuiltInTemplates.BlankId);
            row.Name = "Renamed by an older app version";
            await db.SaveChangesAsync();
        }

        Assert.Equal(1, await H.Templates.RefreshBuiltInsAsync());
        var templates = await H.Templates.ListAsync();
        Assert.Equal(BuiltInTemplates.All.Count, templates.Count);
        Assert.Contains(templates, t => t.Id == BuiltInTemplates.BlankId && t.Name == BuiltInTemplates.Blank.Name);
    }
}
