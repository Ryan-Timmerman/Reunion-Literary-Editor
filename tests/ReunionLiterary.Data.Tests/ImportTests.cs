using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Data.Tests.Infrastructure;

namespace ReunionLiterary.Data.Tests;

/// <summary>Writing a universe's history at its original times (W-07.5, W-07.10, Appendix B.4).</summary>
public abstract class ImportTests(IDatabaseProvider provider) : DataTestBase(provider)
{
    public sealed class Sqlite() : ImportTests(SqliteProvider.Instance);

    public sealed class Postgres(PostgresServer server) : ImportTests(server);

    // Legacy times, all well before the harness clock.
    private static readonly DateTime T0 = new(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private static DateTime T(int seconds) => T0.AddSeconds(seconds);

    /// <summary>Removes <c>&lt;b&gt;</c> tags, so the tests can see the cleaner ran.</summary>
    private sealed class BoldStrippingCleaner : IHtmlCleaner
    {
        public string Clean(string html) => html.Replace("<b>", "", StringComparison.Ordinal).Replace("</b>", "", StringComparison.Ordinal);
    }

    protected override void ConfigureServices(IServiceCollection services) => services.AddSingleton<IHtmlCleaner, BoldStrippingCleaner>();

    // Importing is for server administrators (W-07), so the harness user is one.
    protected override bool UserIsServerAdmin => true;

    private static ImportedNodeRevision Rev(int at, string? parent, string name, bool deleted = false) =>
        new(T(at), parent, name, "", Tag.Default, deleted);

    private static ImportedNode Node(string key, string type, string sort, params ImportedNodeRevision[] revisions) =>
        new(key, type, sort, revisions, []);

    private static ImportedDocumentRevision Doc(int at, string html, params ImportedLabelChange[] labels) => new(T(at), html, labels);

    /// <summary>series → book → chapter → scene with its story text, and a topic; all created at T(1)…T(5).</summary>
    private static List<ImportedNode> Tree() =>
    [
        Node("series", "series", "a0", Rev(1, null, "Series"), Rev(10, null, "Series renamed")),
        Node("book", "book", "a0", Rev(2, "series", "Book")),
        Node("chapter", "chapter", "a0", Rev(3, "book", "Chapter")),
        Node("scene", "scene", "a0", Rev(4, "chapter", "Scene")),
        new("story", "storyText", "a0", [Rev(4, "scene", "Story Text")], [Doc(5, "<p>One <b>two</b></p>"), Doc(20, "<p>One two three</p>", new ImportedLabelChange(T(21), "Draft 1"))]),
        Node("topic", "topic", "a1", Rev(6, null, "Topic")),
    ];

    private static HistoryImport Import(IEnumerable<ImportedNode> nodes, IEnumerable<ImportedReference>? references = null) =>
        new("Imported", "", BuiltInTemplates.TrwEdit3Classic.Structure, T0, BuiltInTemplates.TrwEdit3ClassicId, [.. nodes], [.. references ?? []]);

    [Fact]
    public async Task Only_a_server_administrator_can_import_W07()
    {
        await using var member = H.As(await H.NewUserAsync("Member"), isServerAdmin: false);
        await Assert.ThrowsAsync<UniverseAccessDeniedException>(() => member.Get<ImportService>().ImportAsync(Import(Tree())));
        Assert.Empty(await H.Universes.ListAsync());

        // An administrator can.
        await using var admin = H.As(await H.NewUserAsync("Admin"), isServerAdmin: true);
        var result = await admin.Get<ImportService>().ImportAsync(Import(Tree()));
        Assert.Equal("Imported", result.Universe.Name);
    }

    [Fact]
    public async Task Revisions_keep_their_original_times_and_form_contiguous_chains_W07_10()
    {
        var result = await H.Imports.ImportAsync(Import(Tree()));

        Assert.Equal(T0, result.Universe.CreatedAt);
        var series = result.NodeIds["series"];
        Assert.Equal("Series", (await H.Snapshots.GetNodeAsync(series, T(5)))!.Name);
        Assert.Equal("Series renamed", (await H.Snapshots.GetNodeAsync(series))!.Name);
        Assert.Null(await H.Snapshots.GetNodeAsync(series, T0));

        var history = await H.Snapshots.GetHistoryAsync(series);
        Assert.Equal([T(1), T(10)], history.Select(r => r.ValidFrom));
        Assert.Equal(T(10), history[0].ValidTo);
        Assert.Null(history[1].ValidTo);
        Assert.All(history, r => Assert.Equal(H.UserId, r.EditedBy));

        // The tree as it was: the scene existed at T(4), the topic not until T(6).
        var atFour = await H.Snapshots.GetUniverseNodesAsync(result.Universe.Id, T(4));
        Assert.Contains(atFour, n => n.NodeId == result.NodeIds["scene"]);
        Assert.DoesNotContain(atFour, n => n.NodeId == result.NodeIds["topic"]);
    }

    [Fact]
    public async Task Documents_are_cleaned_and_counted_like_a_save_with_labels_F47()
    {
        var result = await H.Imports.ImportAsync(Import(Tree()));
        var story = result.NodeIds["story"];

        var history = await H.Documents.GetHistoryAsync(story);
        Assert.Equal(["<p>One two</p>", "<p>One two three</p>"], history.Select(d => d.ContentHtml));
        Assert.Equal([2, 3], history.Select(d => d.WordCount));
        Assert.Equal("One two", history[0].PlainText);
        Assert.Equal([T(5), T(20)], history.Select(d => d.ValidFrom));
        Assert.Equal("Draft 1", Assert.Single(await H.Documents.GetLabelsAsync(story)).Text);
        Assert.Empty(await H.Documents.GetLabelsAsync(story, T(20)));
    }

    [Fact]
    public async Task A_document_node_without_content_gets_an_empty_document_at_creation()
    {
        var nodes = Tree();
        nodes.Add(Node("plan", "planningDocument", "a0", Rev(7, "topic", "Plan")));

        var result = await H.Imports.ImportAsync(Import(nodes));

        var document = Assert.Single(await H.Documents.GetHistoryAsync(result.NodeIds["plan"]));
        Assert.Equal(("", 0, T(7)), (document.ContentHtml, document.WordCount, document.ValidFrom));
    }

    [Fact]
    public async Task Reference_lifetimes_are_snapshottable_W07_5()
    {
        var nodes = Tree();
        nodes.Add(Node("person", "person", "a2", Rev(8, null, "Person")));
        var references = new[]
        {
            new ImportedReference("person", "book", "appearsIn", T(9), T(12)),
            new ImportedReference("person", "book", "appearsIn", T(15), null),
            new ImportedReference("story", "person", "crossReference", T(9), null),
        };

        var result = await H.Imports.ImportAsync(Import(nodes, references));
        var person = result.NodeIds["person"];

        Assert.Single(await H.References.GetOutgoingAsync(person, T(10)));
        Assert.Empty(await H.References.GetOutgoingAsync(person, T(13)));
        Assert.Single(await H.References.GetOutgoingAsync(person));
        Assert.Single(await H.References.GetIncomingAsync(person));
    }

    [Fact]
    public async Task Deletes_are_tombstones_and_a_subtree_deleted_together_is_restored_together_F107()
    {
        var nodes = Tree();
        nodes[2] = Node("chapter", "chapter", "a0", Rev(3, "book", "Chapter"), Rev(30, "book", "Chapter", deleted: true));
        nodes[3] = Node("scene", "scene", "a0", Rev(4, "chapter", "Scene"), Rev(30, "chapter", "Scene", deleted: true));
        nodes[4] = nodes[4] with { Revisions = [Rev(4, "scene", "Story Text"), Rev(30, "scene", "Story Text", deleted: true)] };

        var result = await H.Imports.ImportAsync(Import(nodes));

        var log = await H.Snapshots.GetDeleteLogAsync(result.Universe.Id);
        Assert.Contains(log, e => e.NodeId == result.NodeIds["chapter"] && e.DeletedAt == T(30));
        await H.Nodes.UndeleteAsync(result.NodeIds["chapter"]);
        Assert.False((await H.Snapshots.GetNodeAsync(result.NodeIds["story"]))!.IsDeleted);
    }

    [Fact]
    public async Task The_universe_carries_the_imported_structure()
    {
        var structure = BuiltInTemplates.TrwEdit3Classic.Structure;
        var palette = structure.TagPalette.ToArray();
        palette[1] = "#123456";
        var import = Import(Tree()) with
        {
            Structure = structure with
            {
                TagPalette = palette,
                Settings = new Dictionary<string, string>(structure.Settings) { [UniverseSettingKeys.IsProtected] = "true" },
            },
        };

        var result = await H.Imports.ImportAsync(import);

        Assert.Equal("#123456", (await H.Settings.GetPaletteAsync(result.Universe.Id))[1].ColorHex);
        Assert.Equal("true", (await H.Settings.GetSettingsAsync(result.Universe.Id))[UniverseSettingKeys.IsProtected]);
    }

    public static TheoryData<string, DataErrorCode> Refusals => new()
    {
        { "scene under the root", DataErrorCode.ChildNotAllowed },
        { "unknown parent", DataErrorCode.Invalid },
        { "child before parent", DataErrorCode.Invalid },
        { "live under deleted", DataErrorCode.Deleted },
        { "two story texts", DataErrorCode.TooManyChildren },
        { "scene without story text", DataErrorCode.TooFewChildren },
        { "overlapping references", DataErrorCode.DuplicateReference },
        { "reference not allowed", DataErrorCode.ReferenceNotAllowed },
        { "untruncated time", DataErrorCode.Invalid },
        { "times out of order", DataErrorCode.Invalid },
        { "older than the universe", DataErrorCode.Invalid },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public async Task Inconsistent_history_is_refused_and_nothing_is_written(string problem, DataErrorCode code)
    {
        var nodes = Tree();
        var references = new List<ImportedReference>();
        switch (problem)
        {
            case "scene under the root":
                nodes.Add(Node("loose", "scene", "a3", Rev(7, null, "Loose")));
                break;
            case "unknown parent":
                nodes.Add(Node("orphan", "book", "a3", Rev(7, "nowhere", "Orphan")));
                break;
            case "child before parent":
                nodes.Add(Node("early", "book", "a3", Rev(0, "series", "Early")));
                break;
            case "live under deleted":
                nodes[0] = Node("series", "series", "a0", Rev(1, null, "Series"), Rev(10, null, "Series", deleted: true));
                break;
            case "two story texts":
                nodes.Add(Node("story2", "storyText", "a1", Rev(7, "scene", "Second")));
                break;
            case "scene without story text":
                nodes.RemoveAt(4);
                break;
            case "overlapping references":
                references.Add(new ImportedReference("story", "topic", "crossReference", T(7), T(9)));
                references.Add(new ImportedReference("story", "topic", "crossReference", T(8), null));
                break;
            case "reference not allowed":
                references.Add(new ImportedReference("topic", "book", "appearsIn", T(7), null));
                break;
            case "untruncated time":
                nodes.Add(Node("odd", "topic", "a3", new ImportedNodeRevision(T(7).AddTicks(1), null, "Odd", "", Tag.Default, false)));
                break;
            case "times out of order":
                nodes.Add(Node("odd", "topic", "a3", Rev(8, null, "Odd"), Rev(7, null, "Odd")));
                break;
            case "older than the universe":
                nodes.Add(Node("odd", "topic", "a3", new ImportedNodeRevision(T0.AddDays(-1), null, "Odd", "", Tag.Default, false)));
                break;
        }

        await AssertFailsAsync(code, () => H.Imports.ImportAsync(Import(nodes, references)));

        Assert.Empty(await H.Universes.ListAsync(includeArchived: true));
        await using var db = await H.OpenDbAsync();
        Assert.Equal(0, await db.Nodes.CountAsync());
    }
}
