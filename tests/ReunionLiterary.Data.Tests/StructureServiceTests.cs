using Microsoft.EntityFrameworkCore;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>F-111, A.12 "Decided in Phase 8 planning": administrators edit a universe's structure; nothing is deleted, only archived.</summary>
public abstract class StructureServiceTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : StructureServiceTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : StructureServiceTests(server);

    protected override bool UserIsServerAdmin => true;

    /// <summary>A Blank universe plus a "notes" view with a "note" type under the root, and one note.</summary>
    private async Task<(UniverseSummary Universe, UniverseStructure WithNotes, Guid NoteTypeId, NodeSnapshot Note)> BlankWithNotesAsync()
    {
        var universe = await H.Universes.CreateFromTemplateAsync(BuiltInTemplates.BlankId, "Notes");
        var state = await H.Structures.GetAsync(universe.Id);
        var withNotes = state.Structure with
        {
            Views = [.. state.Structure.Views, new ViewDefinition { Key = "notes", Name = "Notes", SortOrder = 2, Kind = ViewKind.List }],
            NodeTypes = [.. state.Structure.NodeTypes, new NodeTypeDefinition { Key = "note", Name = "Note", PluralName = "Notes", DefaultNewName = "New Note", ViewKey = "notes", SortOrder = 2, ColorHex = "#112233" }],
            ChildRules = [.. state.Structure.ChildRules, new ChildRuleDefinition { ParentKey = "universe", ChildKey = "note", ChildDisplay = ChildDisplay.Nested }],
        };
        await H.Structures.ApplyAsync(universe.Id, withNotes, state.Version);
        var noteType = (await H.Universes.GetStructureRowsAsync(universe.Id)).NodeTypes.Single(t => t.Key == "note").Id;
        var note = await H.Nodes.CreateAsync(universe.RootNodeId, noteType, "First note");
        return (universe, withNotes, noteType, note);
    }

    [Fact]
    public async Task Only_a_server_administrator_can_read_or_edit_a_structure_F111_1()
    {
        var u = await H.CreateClassicAsync();
        H.User.IsServerAdmin = false;

        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Structures.GetAsync(u.Id));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Structures.ApplyAsync(u.Id, BuiltInTemplates.Blank.Structure, 0));
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => H.Templates.CreateFromUniverseAsync(u.Id, "Mine", ""));
    }

    [Fact]
    public async Task Applying_an_unchanged_structure_changes_nothing_but_the_version_A12()
    {
        var u = await H.CreateClassicAsync();
        var before = await H.Structures.GetAsync(u.Id);

        var (version, archived) = await H.Structures.ApplyAsync(u.Id, before.Structure, before.Version);

        Assert.Equal(before.Version + 1, version);
        Assert.False(archived.ArchivesAnything);
        var after = await H.Structures.GetAsync(u.Id);
        Assert.Equal(StructureComparison.Normalize(before.Structure), StructureComparison.Normalize(after.Structure));
        Assert.Equal(version, after.Version);
    }

    [Fact]
    public async Task Renaming_and_recoloring_a_type_keeps_its_nodes_and_ids_F111()
    {
        var u = await H.CreateClassicAsync();
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Kaladin");
        var state = await H.Structures.GetAsync(u.Id);
        var edited = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "person" ? t with { Name = "Character", PluralName = "Characters", ColorHex = "#010203" } : t)],
        };

        await H.Structures.ApplyAsync(u.Id, edited, state.Version);

        var rows = await H.Universes.GetStructureRowsAsync(u.Id);
        var type = rows.NodeTypes.Single(t => t.Key == "person");
        Assert.Equal(u.Types["person"], type.Id);
        Assert.Equal(("Character", "Characters", "#010203"), (type.Name, type.PluralName, type.ColorHex));
        Assert.Equal(person.NodeId, (await H.Snapshots.GetNodeAsync(person.NodeId))!.NodeId);
    }

    [Fact]
    public async Task A_removed_child_rule_is_archived_blocks_new_nodes_and_keeps_old_ones_A12()
    {
        // Planning documents are children of many types, so removing one rule leaves the type reachable (A.12 rule 3).
        var u = await H.CreateClassicAsync();
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var outline = await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Outline");
        var state = await H.Structures.GetAsync(u.Id);
        var without = state.Structure with { ChildRules = [.. state.Structure.ChildRules.Where(r => !(r.ParentKey == "series" && r.ChildKey == "planningDocument"))] };

        var (version, _) = await H.Structures.ApplyAsync(u.Id, without, state.Version);

        var rows = await H.Universes.GetStructureRowsAsync(u.Id);
        Assert.True(rows.ChildRules.Single(r => r.ParentNodeTypeId == u.Types["series"] && r.ChildNodeTypeId == u.Types["planningDocument"]).IsArchived);
        await AssertFailsAsync(DataErrorCode.ChildNotAllowed, () => H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Another"));
        Assert.False((await H.Snapshots.GetNodeAsync(outline.NodeId))!.IsDeleted);
        Assert.DoesNotContain(
            (await H.Structures.GetAsync(u.Id)).Structure.ChildRules, r => r.ParentKey == "series" && r.ChildKey == "planningDocument");

        // Adding the pair again un-archives the same row (the pair is unique), and creating works again.
        await H.Structures.ApplyAsync(u.Id, state.Structure, version);
        Assert.Equal(rows.ChildRules.Count, (await H.Universes.GetStructureRowsAsync(u.Id)).ChildRules.Count);
        await H.Nodes.CreateAsync(series.NodeId, u.Types["planningDocument"], "Another");
    }

    [Fact]
    public async Task Archiving_a_view_and_type_with_live_nodes_reports_them_and_keeps_them_F111_2()
    {
        var (universe, withNotes, noteTypeId, note) = await BlankWithNotesAsync();
        var state = await H.Structures.GetAsync(universe.Id);
        var blank = BuiltInTemplates.Blank.Structure with { TagPalette = state.Structure.TagPalette, Settings = state.Structure.Settings };

        var plan = await H.Structures.PlanAsync(universe.Id, blank);
        Assert.Equal(new ArchivedItem("notes", "Notes", 1), Assert.Single(plan.Views));
        Assert.Equal(new ArchivedItem("note", "Note", 1), Assert.Single(plan.NodeTypes));
        Assert.True(plan.TouchesContent);

        var (_, archived) = await H.Structures.ApplyAsync(universe.Id, blank, state.Version);

        Assert.Equal(plan.Views, archived.Views);
        Assert.Equal(plan.NodeTypes, archived.NodeTypes);
        var rows = await H.Universes.GetStructureRowsAsync(universe.Id);
        Assert.True(rows.Views.Single(v => v.Key == "notes").IsArchived);
        Assert.True(rows.NodeTypes.Single(t => t.Id == noteTypeId).IsArchived);
        Assert.False((await H.Snapshots.GetNodeAsync(note.NodeId))!.IsDeleted);
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Nodes.CreateAsync(universe.RootNodeId, noteTypeId, "Second"));

        // Putting them back un-archives them, and the node is still where it was.
        var state2 = await H.Structures.GetAsync(universe.Id);
        await H.Structures.ApplyAsync(universe.Id, withNotes, state2.Version);
        Assert.False((await H.Universes.GetStructureRowsAsync(universe.Id)).NodeTypes.Single(t => t.Id == noteTypeId).IsArchived);
        await H.Nodes.CreateAsync(universe.RootNodeId, noteTypeId, "Second");
    }

    [Fact]
    public async Task An_edit_that_leaves_a_type_unreachable_is_refused_and_writes_nothing_A12()
    {
        var (universe, withNotes, _, _) = await BlankWithNotesAsync();
        var state = await H.Structures.GetAsync(universe.Id);
        var unreachable = withNotes with { Views = [.. withNotes.Views.Where(v => v.Key != "notes")] };

        await AssertFailsAsync(DataErrorCode.InvalidStructure, () => H.Structures.ApplyAsync(universe.Id, unreachable, state.Version));

        Assert.Equal(state.Version, (await H.Structures.GetAsync(universe.Id)).Version);
        Assert.Contains((await H.Structures.GetAsync(universe.Id)).Structure.Views, v => v.Key == "notes");
    }

    [Fact]
    public async Task Whether_a_type_has_documents_cannot_change_once_it_has_nodes_A12()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Kaladin");
        var state = await H.Structures.GetAsync(u.Id);
        var flipped = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "person" ? t with { HasDocument = !t.HasDocument } : t)],
        };

        var ex = await AssertFailsAsync(DataErrorCode.InvalidStructure, () => H.Structures.ApplyAsync(u.Id, flipped, state.Version));
        Assert.Contains("already exist", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_edit_from_an_out_of_date_copy_is_refused_A12()
    {
        var u = await H.CreateClassicAsync();
        var state = await H.Structures.GetAsync(u.Id);
        await H.Structures.ApplyAsync(u.Id, state.Structure, state.Version);

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Structures.ApplyAsync(u.Id, state.Structure, state.Version));
    }

    [Fact]
    public async Task Two_edits_at_once_from_the_same_version_let_one_win_A12()
    {
        var u = await H.CreateClassicAsync();
        var state = await H.Structures.GetAsync(u.Id);
        UniverseStructure Rename(string name) => state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "person" ? t with { Name = name } : t)],
        };

        var outcomes = await Task.WhenAll(
            OutcomeAsync(() => H.Structures.ApplyAsync(u.Id, Rename("Left"), state.Version)),
            OutcomeAsync(() => H.Structures.ApplyAsync(u.Id, Rename("Right"), state.Version)));

        Assert.Single(outcomes, o => o is null);
        Assert.Single(outcomes, o => o == DataErrorCode.Conflict);
        Assert.Equal(state.Version + 1, (await H.Structures.GetAsync(u.Id)).Version);
    }

    [Fact]
    public async Task A_template_made_from_a_universe_holds_its_structure_but_no_content_F111_3()
    {
        var u = await H.CreateClassicAsync();
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Series One");

        var template = await H.Templates.CreateFromUniverseAsync(u.Id, "My saga", "Mine");

        Assert.False(template.IsBuiltIn);
        Assert.Equal(u.Id, template.SourceUniverseId);
        var source = await H.Universes.GetStructureAsync(u.Id);
        // Everything but the manuscript author's name, which is a person's and not a default for whoever uses the template.
        var expected = source with { Settings = source.Settings.Where(p => p.Key != ReunionLiterary.Core.Structures.UniverseSettingKeys.ManuscriptAuthorName).ToDictionary(p => p.Key, p => p.Value) };
        Assert.Equal(StructureComparison.Normalize(expected), StructureComparison.Normalize(template.Structure));
        var created = await H.Universes.CreateFromTemplateAsync(template.Id, "From it");
        Assert.Empty(await H.Snapshots.GetChildrenAsync(created.RootNodeId));
    }

    [Fact]
    public async Task Built_in_templates_are_read_only_but_can_be_duplicated_F111_4()
    {
        var builtIn = await H.Templates.GetAsync(BuiltInTemplates.BlankId);

        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Templates.UpdateAsync(builtIn.Id, "Renamed", "", builtIn.Structure, builtIn.UpdatedAt));
        await AssertFailsAsync(DataErrorCode.Invalid, () => H.Templates.SetArchivedAsync(builtIn.Id, true));

        var copy = await H.Templates.DuplicateAsync(builtIn.Id, "My blank");
        Assert.False(copy.IsBuiltIn);
        Assert.Null(copy.Key);
        H.Tick();
        var edited = await H.Templates.UpdateAsync(copy.Id, "My blank 2", "Changed", copy.Structure, copy.UpdatedAt);
        Assert.Equal("My blank 2", edited.Name);
        Assert.True(edited.UpdatedAt > copy.UpdatedAt);
    }

    [Fact]
    public async Task A_template_edit_from_an_out_of_date_copy_is_refused_and_invalid_ones_are_never_saved_F111_5()
    {
        var copy = await H.Templates.DuplicateAsync(BuiltInTemplates.BlankId, "Copy");
        H.Tick();
        await H.Templates.UpdateAsync(copy.Id, "Copy", "first", copy.Structure, copy.UpdatedAt);

        await AssertFailsAsync(DataErrorCode.Conflict, () => H.Templates.UpdateAsync(copy.Id, "Copy", "second", copy.Structure, copy.UpdatedAt));
        var current = await H.Templates.GetAsync(copy.Id);
        await AssertFailsAsync(DataErrorCode.InvalidStructure,
            () => H.Templates.UpdateAsync(copy.Id, "Copy", "", current.Structure with { TagPalette = ["#FFFFFF"] }, current.UpdatedAt));
        await AssertFailsAsync(DataErrorCode.InvalidStructure, () => H.Templates.CreateAsync("Bad", "", current.Structure with { TagPalette = [] }));
        Assert.Equal("first", (await H.Templates.GetAsync(copy.Id)).Description);
    }

    [Fact]
    public async Task An_archived_template_leaves_the_create_list_but_stays_for_administrators_F111_3()
    {
        var copy = await H.Templates.DuplicateAsync(BuiltInTemplates.BlankId, "Copy");
        Assert.Contains(await H.Templates.ListAsync(), t => t.Id == copy.Id);

        await H.Templates.SetArchivedAsync(copy.Id, true);

        Assert.DoesNotContain(await H.Templates.ListAsync(), t => t.Id == copy.Id);
        Assert.Contains(await H.Templates.ListAllAsync(), t => t.Id == copy.Id && t.IsArchived);
        await H.Templates.SetArchivedAsync(copy.Id, false);
        Assert.Contains(await H.Templates.ListAsync(), t => t.Id == copy.Id);
    }

    private static async Task<DataErrorCode?> OutcomeAsync(Func<Task> write)
    {
        try
        {
            await Task.Run(write);
            return null;
        }
        catch (DataException ex)
        {
            return ex.Code;
        }
    }
}

/// <summary>A.11, F-111.1: an administrator reads and edits any universe's structure, never its content, as the production role.</summary>
public sealed class StructureAdminAccessTests(PostgresServer server) : DataTestBase(server.AsAppRole)
{
    protected override void ConfigureServices(Microsoft.Extensions.DependencyInjection.IServiceCollection services) => services.AddReunionServerAccess();

    [Fact]
    public async Task An_administrator_without_access_reads_and_edits_the_structure_but_not_the_content()
    {
        var u = await H.CreateClassicAsync("Private saga");
        await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Secret series");
        var adminId = await H.NewUserAsync("Admin");
        await using var admin = H.As(adminId, isServerAdmin: true);

        var state = await admin.Get<StructureService>().GetAsync(u.Id);
        Assert.Equal(StructureComparison.Normalize(await H.Universes.GetStructureAsync(u.Id)), StructureComparison.Normalize(state.Structure));
        Assert.Equal(10, state.Structure.TagPalette.Count);

        var edited = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "series" ? t with { Name = "Saga" } : t)],
        };
        await admin.Get<StructureService>().ApplyAsync(u.Id, edited, state.Version);
        Assert.Equal("Saga", (await H.Universes.GetStructureRowsAsync(u.Id)).NodeTypes.Single(t => t.Key == "series").Name);

        var template = await admin.Get<TemplateService>().CreateFromUniverseAsync(u.Id, "From private", "");
        Assert.Equal("Saga", template.Structure.NodeTypes.Single(t => t.Key == "series").Name);

        // Content stays behind the audited self-grant: the same administrator's context sees no node or revision rows.
        await using var db = admin.Get<Microsoft.EntityFrameworkCore.IDbContextFactory<ReunionLiterary.Data.ReunionDbContext>>().CreateDbContext();
        db.SetSessionUser(adminId, isAdmin: true);
        Assert.Equal(0, await db.Nodes.CountAsync());
        Assert.Equal(0, await db.NodeRevisions.CountAsync());
        Assert.Equal(0, await db.DocumentRevisions.CountAsync());
    }

    [Fact]
    public async Task An_administrator_without_access_still_sees_what_each_type_holds_A11()
    {
        var u = await H.CreateClassicAsync("Private saga");
        var kaladin = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Kaladin");
        await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Dalinar");
        var adminId = await H.NewUserAsync("Admin");
        await using var admin = H.As(adminId, isServerAdmin: true);
        var structures = admin.Get<StructureService>();
        var state = await structures.GetAsync(u.Id);

        // Removing Person must say it holds 2 nodes, though the administrator can't see them.
        var removal = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Where(t => t.Key != "person")],
            ChildRules = [.. state.Structure.ChildRules.Where(r => r.ParentKey != "person" && r.ChildKey != "person")],
            ReferenceRules = [.. state.Structure.ReferenceRules.Where(r => r.SourceTypeKey != "person" && r.TargetTypeKey != "person")],
        };
        var plan = await structures.PlanAsync(u.Id, removal);
        Assert.Equal(("person", 2), plan.NodeTypes.Select(t => (t.Key, t.Count)).Single(t => t.Key == "person"));

        // And turning documents on under existing people is refused, not silently allowed.
        var withDocument = state.Structure with
        {
            NodeTypes = [.. state.Structure.NodeTypes.Select(t => t.Key == "person" ? t with { HasDocument = !t.HasDocument } : t)],
        };
        var refused = await Assert.ThrowsAsync<DataException>(() => structures.ApplyAsync(u.Id, withDocument, state.Version));
        Assert.Equal(DataErrorCode.InvalidStructure, refused.Code);
        Assert.NotEqual(Guid.Empty, kaladin.NodeId);
    }

    [Fact]
    public async Task An_ordinary_user_cannot_read_a_structure_they_have_no_access_to()
    {
        var u = await H.CreateClassicAsync();
        var otherId = await H.NewUserAsync("Other");
        await using var other = H.As(otherId);

        await using var db = other.Get<Microsoft.EntityFrameworkCore.IDbContextFactory<ReunionLiterary.Data.ReunionDbContext>>().CreateDbContext();
        db.SetSessionUser(otherId, isAdmin: false);
        Assert.Equal(0, await db.NodeTypes.CountAsync(t => t.UniverseId == u.Id));
        Assert.Equal(0, await db.TagPalette.CountAsync(p => p.UniverseId == u.Id));
    }
}
