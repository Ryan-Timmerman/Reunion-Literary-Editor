using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Protection;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>What each provider must get right: migrations, UTC timestamps, ordinal sort keys.</summary>
public abstract class ProviderTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ProviderTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ProviderTests(server);

    [Fact]
    public async Task Migrations_match_the_model_R14()
    {
        await using var db = await H.OpenDbAsync();

        Assert.False(db.Database.HasPendingModelChanges(), "Run `dotnet ef migrations add` for this provider.");
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Timestamps_round_trip_as_UTC_truncated_to_microseconds()
    {
        var u = await H.CreateClassicAsync();
        H.Clock.SetUtcNow(new DateTimeOffset(2026, 7, 8, 9, 10, 11, TimeSpan.Zero).AddTicks(1_234_567));

        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        var read = await H.Snapshots.GetNodeAsync(person.NodeId);

        Assert.Equal(DateTimeKind.Utc, read!.ValidFrom.Kind);
        Assert.Equal(new DateTime(2026, 7, 8, 9, 10, 11, DateTimeKind.Utc).AddTicks(1_234_560), read.ValidFrom);
    }

    [Fact]
    public async Task Sort_keys_are_ordered_ordinally_by_the_database_A6()
    {
        var u = await H.CreateClassicAsync();
        var a = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "a0");
        var first = await H.Nodes.CreateAsync(u.Root, u.Types["series"], "Zz", NodePosition.First);
        Assert.Equal("a0", a.Sort);
        Assert.Equal("Zz", first.Sort); // uppercase sorts before lowercase ordinally, not in English

        await using var db = await H.OpenDbAsync();
        var inSqlOrder = await db.NodeRevisions.Where(r => r.ParentNodeId == u.Root && r.ValidTo == null)
            .OrderBy(r => r.Sort).Select(r => r.Sort).ToListAsync();

        Assert.Equal(["Zz", "a0"], inSqlOrder);
    }

    [Fact]
    public async Task Rows_cannot_point_into_another_universe_A3()
    {
        var a = await H.CreateClassicAsync("A");
        var b = await H.CreateClassicAsync("B");

        // A node in B whose type belongs to A.
        await using (var db = await H.OpenDbAsync())
        {
            db.Nodes.Add(new Entities.Node { Id = Guid.CreateVersion7(), UniverseId = b.Id, NodeTypeId = a.Types["person"], CreatedAt = H.Now, CreatedBy = H.UserId });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // A revision whose UniverseId copy disagrees with its node's.
        await using (var db = await H.OpenDbAsync())
        {
            db.NodeRevisions.Add(new Entities.NodeRevision
            {
                Id = Guid.CreateVersion7(), NodeId = a.Root, UniverseId = b.Id, ParentNodeId = b.Root,
                Name = "x", Description = "", Sort = "a0", ValidFrom = H.Now, EditedBy = H.UserId,
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
    }
}

/// <summary>The encryption-readiness seams (A.13) and the access abstraction.</summary>
public abstract class SeamTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : SeamTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : SeamTests(server);

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddScoped<IContentProtector, MarkingProtector>();

    [Fact]
    public async Task Content_columns_are_stored_through_the_content_protector_A13()
    {
        var u = await H.CreateClassicAsync("Secret universe");
        var topic = await H.Nodes.CreateAsync(u.Root, u.Types["topic"], "Secret topic");
        await H.Nodes.EditAsync(topic.RevisionId, new NodeEdit("Secret topic", "Secret description", Tag.Default));
        var document = await H.Nodes.CreateAsync(topic.NodeId, u.Types["planningDocument"]);
        var saved = await H.Documents.SaveAsync((await H.Documents.GetAsync(document.NodeId))!.RevisionId, "<p>Secret words</p>");
        await H.Documents.LabelAsync(saved.RevisionId, "Secret label");
        await H.Documents.AutoSaveAsync(saved.RevisionId, "<p>Secret draft</p>");

        await using var db = await H.OpenDbAsync();
        var stored = new List<string>();
        stored.AddRange(await db.NodeRevisions.Select(r => r.Name).ToListAsync());
        stored.AddRange(await db.NodeRevisions.Select(r => r.Description).ToListAsync());
        stored.AddRange(await db.DocumentRevisions.Select(r => r.ContentHtml).ToListAsync());
        stored.AddRange(await db.DocumentRevisions.Select(r => r.PlainText).ToListAsync());
        stored.AddRange(await db.DocumentVersionTags.Select(r => r.Text).ToListAsync());
        stored.AddRange(await db.DocumentAutoSaves.Select(r => r.ContentHtml).ToListAsync());
        Assert.All(stored, value => Assert.StartsWith(MarkingProtector.PrefixFor(u.Id), value, StringComparison.Ordinal));

        // …and every read gives the plaintext back.
        Assert.Equal("Secret universe", (await H.Universes.GetAsync(u.Id)).Name);
        Assert.Equal("Secret description", (await H.Snapshots.GetNodeAsync(topic.NodeId))!.Description);
        Assert.Equal("<p>Secret words</p>", (await H.Documents.GetAsync(document.NodeId))!.ContentHtml);
        Assert.Equal("Secret words", (await H.Documents.GetAsync(document.NodeId))!.PlainText);
        Assert.Equal(2, saved.WordCount);
        Assert.Equal("Secret label", Assert.Single(await H.Documents.GetLabelsAsync(document.NodeId)).Text);
        Assert.Equal("<p>Secret draft</p>", (await H.Documents.GetAutoSaveAsync(document.NodeId))!.ContentHtml);

        await H.Nodes.DeleteAsync((await H.Snapshots.GetNodeAsync(topic.NodeId))!.RevisionId);
        Assert.Contains("Secret topic", (await H.Snapshots.GetDeleteLogAsync(u.Id)).Select(e => e.Name));
    }

    [Fact]
    public async Task Imported_content_is_stored_through_the_content_protector_A13()
    {
        H.User.IsServerAdmin = true; // importing is for administrators (W-07)
        var t = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var import = new HistoryImport(
            "Secret import",
            "",
            Core.Structures.BuiltInTemplates.TrwEdit3Classic.Structure,
            t,
            null,
            [
                new ImportedNode("topic", "topic", "a0", [new ImportedNodeRevision(t, null, "Secret topic", "Secret description", Tag.Default, false)], []),
                new ImportedNode("plan", "planningDocument", "a0", [new ImportedNodeRevision(t, "topic", "Secret plan", "", Tag.Default, false)],
                    [new ImportedDocumentRevision(t, "<p>Secret words</p>", [new ImportedLabelChange(t, "Secret label")])]),
            ],
            []);

        var result = await H.Imports.ImportAsync(import);

        await using var db = await H.OpenDbAsync();
        var stored = new List<string>();
        stored.AddRange(await db.NodeRevisions.Select(r => r.Name).ToListAsync());
        stored.AddRange(await db.NodeRevisions.Select(r => r.Description).ToListAsync());
        stored.AddRange(await db.DocumentRevisions.Select(r => r.ContentHtml).ToListAsync());
        stored.AddRange(await db.DocumentRevisions.Select(r => r.PlainText).ToListAsync());
        stored.AddRange(await db.DocumentVersionTags.Select(r => r.Text).ToListAsync());
        Assert.All(stored, value => Assert.StartsWith(MarkingProtector.PrefixFor(result.Universe.Id), value, StringComparison.Ordinal));
        Assert.Equal("Secret words", (await H.Documents.GetAsync(result.NodeIds["plan"]))!.PlainText);
    }

    [Fact]
    public async Task The_dates_of_a_timed_link_are_content_stored_through_the_protector_A13()
    {
        H.User.IsServerAdmin = true;
        var u = await H.CreateClassicAsync("Dated");
        var state = await H.Structures.GetAsync(u.Id);
        await H.Structures.ApplyAsync(u.Id, state.Structure with
        {
            ReferenceTypes = [.. state.Structure.ReferenceTypes.Select(t => t.Key == "appearsIn" ? t with { IsTimed = true } : t)],
        }, state.Version);
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);

        var link = await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"], "1955-06", "");
        await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"], "1990", "1991");
        H.Tick();
        await H.References.UpdatePeriodAsync(link.Id, "1955-06", "1960");

        await using var db = await H.OpenDbAsync();
        var starts = await db.NodeReferences.Select(r => r.StartText).ToListAsync();
        var ends = await db.NodeReferences.Select(r => r.EndText).Where(e => e != "").ToListAsync();
        Assert.All(starts, v => Assert.StartsWith(MarkingProtector.PrefixFor(u.Id), v, StringComparison.Ordinal));
        Assert.All(ends, v => Assert.StartsWith(MarkingProtector.PrefixFor(u.Id), v, StringComparison.Ordinal));
        Assert.Equal(["1955-06", "1990"], (await H.References.GetOutgoingAsync(person.NodeId)).Select(r => r.Start).Order().ToList());
    }

    /// <summary>
    /// A stand-in for encryption: marks stored values with their universe, so the test sees which path
    /// wrote them, and a value read back under the wrong universe fails, as it would with real keys.
    /// </summary>
    private sealed class MarkingProtector : IContentProtector
    {
        public static string PrefixFor(Guid universeId) => $"enc:test:{universeId}:";

        public string Protect(Guid universeId, string plaintext) => PrefixFor(universeId) + plaintext;

        public string Unprotect(Guid universeId, string stored) =>
            stored.StartsWith(PrefixFor(universeId), StringComparison.Ordinal)
                ? stored[PrefixFor(universeId).Length..]
                : throw new InvalidOperationException("Read a value that wasn't protected for this universe.");
    }
}

/// <summary>Every service asks <see cref="IUniverseAccess"/> before touching a universe (Phase 6 plugs in the real rules).</summary>
public abstract class AccessTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : AccessTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : AccessTests(server);

    private RecordingAccess Access => (RecordingAccess)H.Get<IUniverseAccess>();

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddScoped<IUniverseAccess, RecordingAccess>();

    [Fact]
    public async Task Every_service_method_checks_the_right_role_on_the_right_universe()
    {
        var u = await H.CreateClassicAsync();
        await H.CreateClassicAsync("Another universe"); // so a check against the wrong universe would show
        var person = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        var gone = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Gone");
        await H.Nodes.DeleteAsync(gone.RevisionId);
        var series = await H.Nodes.CreateAsync(u.Root, u.Types["series"]);
        var book = await H.Nodes.CreateAsync(series.NodeId, u.Types["book"]);
        var reference = await H.References.AddAsync(person.NodeId, book.NodeId, u.ReferenceTypes["appearsIn"]);
        var document = await H.Nodes.CreateAsync(person.NodeId, u.Types["planningDocument"]);
        var revision = (await H.Documents.GetAsync(document.NodeId))!.RevisionId;
        await H.Documents.LabelAsync(revision, "Label");
        Access.Checks.Clear();

        // Viewers can't write.
        Access.MaximumRole = UniverseRole.Viewer;
        await DeniedAsync(() => H.Nodes.CreateAsync(u.Root, u.Types["person"]));
        await DeniedAsync(() => H.Nodes.EditAsync(person.RevisionId, new NodeEdit("x", "", Tag.Default)));
        await DeniedAsync(() => H.Nodes.MoveAsync(person.RevisionId, u.Root));
        await DeniedAsync(() => H.Nodes.DeleteAsync(person.RevisionId));
        await DeniedAsync(() => H.Nodes.UndeleteAsync(gone.NodeId, null));
        await DeniedAsync(() => H.Documents.SaveAsync(revision, "<p>x</p>"));
        await DeniedAsync(() => H.Documents.AutoSaveAsync(revision, "<p>x</p>"));
        await DeniedAsync(() => H.Documents.LabelAsync(revision, "x"));
        await DeniedAsync(() => H.Documents.RemoveLabelAsync(revision));
        await DeniedAsync(() => H.References.AddAsync(person.NodeId, series.NodeId, u.ReferenceTypes["crossReference"]));
        await DeniedAsync(() => H.References.RemoveAsync(reference.Id));

        // Editors can't change settings or the palette; only the owner archives.
        Access.MaximumRole = UniverseRole.Editor;
        await DeniedAsync(() => H.Settings.SetSettingAsync(u.Id, "WordsPerPage", "1"));
        await DeniedAsync(() => H.Settings.SetPaletteSlotAsync(u.Id, 1, "#123456", null));
        var root = (await H.Snapshots.GetNodeAsync(u.Root))!;
        await DeniedAsync(() => H.Universes.RenameAsync(u.Id, root.RevisionId, "Renamed", ""));
        Access.MaximumRole = UniverseRole.Manager;
        await DeniedAsync(() => H.Universes.ArchiveAsync(u.Id));
        await DeniedAsync(() => H.Universes.UnarchiveAsync(u.Id));

        // Without a role, nothing can be read.
        Access.MaximumRole = UniverseRole.None;
        await DeniedAsync(() => H.Snapshots.GetNodeAsync(person.NodeId));
        await DeniedAsync(() => H.Snapshots.GetChildrenAsync(u.Root));
        await DeniedAsync(() => H.Snapshots.GetUniverseNodesAsync(u.Id));
        await DeniedAsync(() => H.Snapshots.GetNodesOfTypeAsync(u.Id, u.Types["person"]));
        await DeniedAsync(() => H.Snapshots.GetSubtreeAsync(u.Root));
        await DeniedAsync(() => H.Snapshots.GetHistoryAsync(person.NodeId));
        await DeniedAsync(() => H.Snapshots.GetDeleteLogAsync(u.Id));
        await DeniedAsync(() => H.Snapshots.GetDeleteActionsAsync(u.Id));
        await DeniedAsync(() => H.Snapshots.GetEditTimelineAsync(u.Id));
        await DeniedAsync(() => H.Documents.GetWordCountsAsync(u.Id));
        await DeniedAsync(() => H.Documents.GetLibraryAsync(u.Id));
        await DeniedAsync(() => H.Documents.GetAutoSavesAsync(u.Id));
        await DeniedAsync(() => H.Documents.RestoreRevisionAsync(revision, revision));
        await DeniedAsync(() => H.Documents.OverwriteWithAutoSaveAsync(document.NodeId, revision, DateTime.UnixEpoch));
        await DeniedAsync(() => H.Documents.GetAsync(document.NodeId));
        await DeniedAsync(() => H.Documents.GetHistoryAsync(document.NodeId));
        await DeniedAsync(() => H.Documents.GetAutoSaveAsync(document.NodeId));
        await DeniedAsync(() => H.Documents.DiscardAutoSaveAsync(document.NodeId));
        await DeniedAsync(() => H.Documents.GetLabelsAsync(document.NodeId));
        await DeniedAsync(() => H.References.GetOutgoingAsync(person.NodeId));
        await DeniedAsync(() => H.References.GetIncomingAsync(book.NodeId));
        await DeniedAsync(() => H.References.GetOfTypeAsync(u.Id, u.ReferenceTypes["appearsIn"]));
        await DeniedAsync(() => H.Settings.GetSettingsAsync(u.Id));
        await DeniedAsync(() => H.Settings.GetPaletteAsync(u.Id));
        await DeniedAsync(() => H.Universes.GetAsync(u.Id));
        await DeniedAsync(() => H.Universes.GetStructureAsync(u.Id));
        await DeniedAsync(() => H.Universes.GetStructureRowsAsync(u.Id));
        await DeniedAsync(() => H.Universes.CreateFromUniverseAsync(u.Id, "Copy"));

        // Every check was about this universe, never the other one.
        Assert.All(Access.Checks, check => Assert.Equal(u.Id, check.UniverseId));

        // The universe list and the dashboard's activity leave out what the user can't see.
        Assert.Empty(await H.Universes.ListAsync(includeArchived: true));
        Assert.Empty(await H.Universes.GetActivityAsync([u.Id]));
    }

    [Fact]
    public async Task A_user_without_access_learns_nothing_about_a_revisions_state()
    {
        var u = await H.CreateClassicAsync();
        var created = await H.Nodes.CreateAsync(u.Root, u.Types["person"]);
        await H.Nodes.EditAsync(created.RevisionId, new NodeEdit("Edited", "", Tag.Default)); // created is now stale
        var gone = await H.Nodes.CreateAsync(u.Root, u.Types["person"], "Gone");
        await H.Nodes.DeleteAsync(gone.RevisionId);
        var tombstone = (await H.Snapshots.GetNodeAsync(gone.NodeId))!;
        var root = (await H.Snapshots.GetNodeAsync(u.Root))!;
        Access.MaximumRole = UniverseRole.None;

        // Without access: denied, not Conflict or Deleted.
        await DeniedAsync(() => H.Nodes.EditAsync(created.RevisionId, new NodeEdit("x", "", Tag.Default)));
        await DeniedAsync(() => H.Nodes.MoveAsync(created.RevisionId, u.Root));
        await DeniedAsync(() => H.Nodes.DeleteAsync(tombstone.RevisionId));
        await DeniedAsync(() => H.Universes.RenameAsync(u.Id, created.RevisionId, "x", ""));
        await DeniedAsync(() => H.Universes.RenameAsync(u.Id, root.RevisionId, "x", ""));
    }

    private static Task<UniverseAccessDeniedException> DeniedAsync(Func<Task> action) => Assert.ThrowsAsync<UniverseAccessDeniedException>(action);

    /// <summary>Allows up to <see cref="MaximumRole"/> and records every check.</summary>
    private sealed class RecordingAccess : IUniverseAccess
    {
        public UniverseRole MaximumRole { get; set; } = UniverseRole.Owner;

        public List<(Guid UniverseId, UniverseRole Required)> Checks { get; } = [];

        public ValueTask EnsureAsync(Guid universeId, UniverseRole required, CancellationToken cancellationToken = default)
        {
            lock (Checks)
            {
                Checks.Add((universeId, required));
            }

            return required <= MaximumRole ? ValueTask.CompletedTask : throw new UniverseAccessDeniedException(universeId, required);
        }
    }
}
