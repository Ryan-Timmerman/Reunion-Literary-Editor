using System.ComponentModel;
using System.Globalization;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;
using ReunionLiterary.Core.Text;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Html;

namespace ReunionLiterary.Server.Agents;

// What the tools return. Plain records, serialized as JSON for the agent; IDs are what the agent passes back.

public sealed record AgentUniverse(Guid Id, string Name, string Description, string Role, Guid RootItemId);

public sealed record AgentUniverses(IReadOnlyList<AgentUniverse> Universes, bool Truncated);

/// <summary>
/// Dates is "none", "point" (a start only) or "period" (a start and an optional end). <see cref="Holds"/> and <see cref="GoesUnder"/>
/// are type keys; <see cref="OnlyOne"/> are those of <see cref="Holds"/> an item can have just one of.
/// </summary>
public sealed record AgentItemType(
    Guid Id, string Key, string Name, bool HasDocument, IReadOnlyList<Guid> AllowedChildTypeIds, IReadOnlyList<string> Holds,
    IReadOnlyList<string> GoesUnder, IReadOnlyList<string> OnlyOne, string Dates, string? About);

/// <summary>An allowed source and target item type; null means any type.</summary>
public sealed record AgentLinkRule(Guid? SourceTypeId, Guid? TargetTypeId);

/// <summary>Rules are the pairs allowed; none means any pair. A link type that isn't directional matches them either way round.</summary>
public sealed record AgentLinkType(
    Guid Id, string Key, string Name, string ForwardLabel, string ReverseLabel, bool Directional, bool Timed, IReadOnlyList<AgentLinkRule> Rules);

/// <summary><see cref="Outline"/> is the whole structure in plain words: what goes inside what.</summary>
public sealed record AgentStructure(
    Guid UniverseId, Guid RootItemId, string Outline, IReadOnlyList<AgentItemType> ItemTypes, IReadOnlyList<AgentLinkType> LinkTypes, bool Truncated);

/// <summary>A tag's shape and the palette slots of its colors.</summary>
public sealed record AgentTag(string Shape, int Fill, int Stroke, int Background);

public sealed record AgentPaletteSlot(int Slot, string ColorHex, string? Label);

/// <summary>A change to a tag: what is null stays as it is.</summary>
public sealed record AgentTagChange(string? Shape = null, int? Fill = null, int? Stroke = null, int? Background = null);

public sealed record AgentLink(
    Guid LinkId, Guid LinkTypeId, Guid SourceItemId, string SourceName, Guid TargetItemId, string TargetName, string Start, string End);

public sealed record AgentLinks(IReadOnlyList<AgentLink> Links, bool Truncated);

/// <summary>ContainedItems: How many items under it were deleted with it, and come back with it.</summary>
public sealed record AgentDeletedItem(
    Guid ItemId, Guid TypeId, string TypeName, string Name, Guid? ParentId, DateTime DeletedAt, bool DeletedByAgent, int ContainedItems);

public sealed record AgentDeletedItems(IReadOnlyList<AgentDeletedItem> Items, bool Truncated);

public sealed record AgentTreeItem(Guid Id, Guid? ParentId, Guid TypeId, string TypeName, string Name, int Depth);

public sealed record AgentTree(IReadOnlyList<AgentTreeItem> Items, bool Truncated);

public sealed record AgentItem(
    Guid Id, Guid UniverseId, Guid? ParentId, Guid TypeId, string TypeName, string Name, string Description, bool IsDeleted, Guid RevisionId,
    DateTime ChangedAt, bool ChangedByAgent, Guid? DocumentRevisionId, int? DocumentWords, string Start, string End, AgentTag Tag,
    IReadOnlyList<AgentPaletteSlot> Palette, IReadOnlyList<AgentTreeItem>? AlsoCreated = null, string? Note = null);

public sealed record AgentDocument(Guid ItemId, Guid RevisionId, string Format, string Content, int Words, DateTime SavedAt, bool SavedByAgent);

public sealed record AgentSearchHit(Guid ItemId, string ItemName, string Kind, string Excerpt, bool IsDeleted);

public sealed record AgentSearchResults(IReadOnlyList<AgentSearchHit> Hits, int TotalDocuments, int TotalNames, string? Note);

public sealed record AgentRevision(Guid RevisionId, string Kind, DateTime At, Guid EditedBy, bool ByAgent, string? Name, int? Words, string? Label = null);

/// <summary>
/// The MCP tools (W-14.4): thin wrappers over the data services, which check access (capped at Editor for agents), write history and keep
/// the search index, exactly as for a person. The tools add only what is about agents: the call limit, Markdown, and refusing writes while
/// a person is editing the document or the universe is protected (W-14.5). Not offered: sharing, ownership, admin, structure, exports.
/// </summary>
/// <remarks>
/// Every check (protection, presence, drafts) is made on the item the agent names, and a write is refused unless the revision it passes
/// belongs to that item, so a revision ID from elsewhere can't take the write past them. Presence is checked as late as possible before
/// the write, but outside its transaction: a person who opens the document in between is still protected by the revision check (their
/// save conflicts, nothing is lost).
/// </remarks>
[McpServerToolType]
public sealed partial class ReunionMcpTools(
    UniverseService universes,
    SnapshotService snapshots,
    NodeService nodes,
    DocumentService documents,
    SearchService search,
    SettingsService settings,
    ReferenceService references,
    ServerSettingsService serverSettings,
    IDocumentPresence presence,
    IHtmlCleaner cleaner,
    AgentToolRunner runner)
{
    private const string FormatDescription = "\"markdown\" (default), \"html\" or \"text\" (plain text, read only).";

    private const string AsOfDescription =
        "Read it as it was at this time: ISO 8601 with \"Z\" or an offset, such as 2026-12-18T10:00:00Z; omit for now.";

    private const string DateDescription =
        "A year (1955), month (1955-06) or day (1955-06-12), with an optional time, on item types that have dates (get_structure).";

    private const string PositionDescription = "Give at most one of \"first\", \"beforeItemId\" and \"afterItemId\"; with none it goes last.";

    [McpServerTool(Name = "list_universes", ReadOnly = true),
     Description("The universes (writing projects) you can use, with your role in each. \"truncated\" is true if there are more than were listed.")]
    public Task<AgentUniverses> ListUniversesAsync(CancellationToken ct = default) => RunAsync(async () =>
    {
        var max = await MaxItemsAsync(ct);
        var all = await universes.ListAsync(ct: ct);
        return new AgentUniverses([.. all.Take(max).Select(u => new AgentUniverse(u.Id, u.Name, u.Description, u.Role.ToString(), u.RootNodeId))], all.Count > max);
    });

    [McpServerTool(Name = "get_structure", ReadOnly = true),
     Description("A universe's item types (books, chapters, characters, documents...), what each may hold and go under, whether they have "
        + "dates, and its link types with the pairs they allow. Use a type's key (or ID) with create_item and add_link.")]
    public Task<AgentStructure> GetStructureAsync([Description("The universe.")] Guid universeId, CancellationToken ct = default) => RunAsync(async () =>
    {
        var max = await MaxItemsAsync(ct);
        var rows = await universes.GetStructureRowsAsync(universeId, ct);
        var live = rows.LiveTypes();
        var links = rows.ReferenceTypes.Where(t => !t.IsArchived).ToList();
        return new AgentStructure(
            universeId,
            (await universes.GetAsync(universeId, ct)).RootNodeId,
            StructureOutline.Write(await universes.GetStructureAsync(universeId, ct)),
            [.. live.Take(max).Select(t => new AgentItemType(
                t.Id, t.Key, t.Name, t.HasDocument,
                [.. rows.Holds(t.Id).Select(c => c.Id)],
                [.. rows.Holds(t.Id).Select(c => c.Key)],
                [.. rows.GoesUnder(t.Id).Select(u => u.Key)],
                [.. rows.Holds(t.Id).Where(c => rows.Rule(t.Id, c.Id)!.MaxChildren == 1).Select(c => c.Key)],
                t.DateMode.ToString().ToLowerInvariant(),
                AgentStructureText.About(t)))],
            [.. links.Take(max).Select(t => new AgentLinkType(
                t.Id, t.Key, t.Name, t.ForwardLabel, t.ReverseLabel, t.IsDirectional, t.IsTimed,
                [.. rows.ReferenceRules.Where(r => r.ReferenceTypeId == t.Id && !r.IsArchived).Select(r => new AgentLinkRule(r.SourceNodeTypeId, r.TargetNodeTypeId))]))],
            live.Count > max || links.Count > max);
    });

    [McpServerTool(Name = "get_tree", ReadOnly = true),
     Description("The items under an item (a universe's root item for all of it), in order, with their depth. Deleted items are left out.")]
    public Task<AgentTree> GetTreeAsync(
        [Description("The item to start from.")] Guid itemId,
        [Description("How many levels down (default all).")] int? maxDepth = null,
        [Description(AsOfDescription)] string? asOf = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var at = ParseAsOf(asOf);
        var max = await MaxItemsAsync(ct);
        var rows = (await snapshots.GetSubtreeAsync(await ItemIdAsync(itemId, ct), at, ct))
            .Where(t => !t.Node.IsDeleted && (maxDepth is not { } d || t.Depth <= d)).ToList();
        if (rows.Count == 0)
        {
            return new AgentTree([], false);
        }

        var structure = await universes.GetStructureRowsAsync(rows[0].Node.UniverseId, ct);
        return new AgentTree([.. rows.Take(max).Select(t => TreeItem(structure, t.Node, t.Depth))], rows.Count > max);
    });

    [McpServerTool(Name = "get_item", ReadOnly = true),
     Description("One item: name, description, type, dates, tag (with the universe's tag palette: each slot's color and meaning), and its revision ID "
        + "(needed to edit, move or delete it) and its document's revision ID if it has one.")]
    public Task<AgentItem> GetItemAsync(
        [Description("The item.")] Guid itemId,
        [Description(AsOfDescription)] string? asOf = null,
        CancellationToken ct = default) => RunAsync(async () => await ItemAsync(await ItemIdAsync(itemId, ct), ParseAsOf(asOf), ct));

    private async Task<AgentItem> ItemAsync(Guid itemId, DateTime? at, CancellationToken ct)
    {
        var node = await snapshots.GetNodeAsync(itemId, at, ct) ?? throw new McpException($"There is no item {itemId} at that time.");
        var document = await documents.GetAsync(itemId, at, ct);
        var palette = await settings.GetPaletteAsync(node.UniverseId, at, ct);

        // As the app shows them: a type keeps dates it no longer has, hidden (NodeDateMode).
        var rows = await universes.GetStructureRowsAsync(node.UniverseId, ct);
        var mode = rows.NodeTypes.FirstOrDefault(t => t.Id == node.NodeTypeId)?.DateMode ?? NodeDateMode.None;
        return new AgentItem(
            node.NodeId, node.UniverseId, node.ParentNodeId, node.NodeTypeId, rows.TypeName(node.NodeTypeId), node.Name, node.Description, node.IsDeleted, node.RevisionId,
            node.ValidFrom, node.AgentTokenId is not null, document?.RevisionId, document?.WordCount,
            mode == NodeDateMode.None ? "" : node.Start, mode == NodeDateMode.Period ? node.End : "",
            new AgentTag(node.Tag.Shape.ToString(), node.Tag.Fill, node.Tag.Stroke, node.Tag.Background),
            [.. palette.Select(p => new AgentPaletteSlot(p.Slot, p.ColorHex, p.Label))]);
    }

    [McpServerTool(Name = "read_document", ReadOnly = true),
     Description("An item's document text, with the revision ID that save_document needs.")]
    public Task<AgentDocument> ReadDocumentAsync(
        [Description("The item whose document to read.")] Guid itemId,
        [Description(FormatDescription)] string? format = null,
        [Description(AsOfDescription)] string? asOf = null,
        CancellationToken ct = default) => RunAsync(async () => await DocumentAsync(await ItemIdAsync(itemId, ct), format, ParseAsOf(asOf), ct));

    private async Task<AgentDocument> DocumentAsync(Guid itemId, string? format, DateTime? at, CancellationToken ct)
    {
        var kind = ParseFormat(format, allowText: true);
        var document = await documents.GetAsync(itemId, at, ct) ?? throw new McpException("That item has no document.");
        var content = kind switch
        {
            "html" => document.ContentHtml,
            "text" => document.PlainText,
            _ => DocumentMarkdown.FromHtml(document.ContentHtml),
        };
        return new AgentDocument(itemId, document.RevisionId, kind, content, document.WordCount, document.ValidFrom, document.AgentTokenId is not null);
    }

    [McpServerTool(Name = "search", ReadOnly = true), Description("Searches a universe's documents and item names. Words match their other forms (walk, walked).")]
    public Task<AgentSearchResults> SearchAsync(
        [Description("The universe.")] Guid universeId,
        [Description("The words to look for.")] string text,
        [Description("Search document text (default true).")] bool? documents = null,
        [Description("Search item names and descriptions (default true).")] bool? names = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var max = Math.Min(await MaxItemsAsync(ct), SearchRequest.DefaultTake);
        var results = await search.SearchAsync(new SearchRequest(universeId, text, documents ?? true, names ?? true, Take: max), ct);
        static string Excerpt(SearchHit h) => string.Concat(h.Excerpt.Parts.Select(p => p.Text));
        return new AgentSearchResults(
            [.. results.Documents.Concat(results.Names).Select(h => new AgentSearchHit(h.NodeId, h.NodeName, h.Kind == SearchHitKind.Document ? "document" : "name", Excerpt(h), h.NodeIsDeleted))],
            results.TotalDocuments, results.TotalNames, results.UnavailableReason);
    });

    [McpServerTool(Name = "get_history", ReadOnly = true), Description("An item's changes, newest first: its name and place, and its document's saves, with their version labels.")]
    public Task<IReadOnlyList<AgentRevision>> GetHistoryAsync([Description("The item.")] Guid itemId, CancellationToken ct = default) => RunAsync<IReadOnlyList<AgentRevision>>(async () =>
    {
        var max = await MaxItemsAsync(ct);
        itemId = await ItemIdAsync(itemId, ct);
        var item = (await snapshots.GetHistoryAsync(itemId, ct))
            .Select(n => new AgentRevision(n.RevisionId, n.IsDeleted ? "deleted" : "item", n.ValidFrom, n.EditedBy, n.AgentTokenId is not null, n.Name, null));

        // The revision list without content: the text of every revision is never read (or decrypted) just to list it.
        var labels = (await documents.GetLabelsAsync(itemId, ct: ct)).ToDictionary(l => l.DocumentRevisionId, l => l.Text);
        var text = (await documents.GetRevisionsAsync(itemId, ct))
            .Select(d => new AgentRevision(
                d.RevisionId, "document", d.ValidFrom, d.EditedBy, d.AgentTokenId is not null, null, d.WordCount, labels.GetValueOrDefault(d.RevisionId)));
        return [.. item.Concat(text).OrderByDescending(r => r.At).Take(max)];
    });

    [McpServerTool(Name = "create_item", Destructive = false),
     Description("Adds an item (a chapter, a character, a document...) under a parent item, at the end unless a position is given. get_structure "
        + "says which types a parent may hold. Check typeName in the answer. Items listed in alsoCreated were made with it: don't add them again. "
        + PositionDescription)]
    public Task<AgentItem> CreateItemAsync(
        [Description("The parent item.")] Guid parentItemId,
        [Description("The item type: its key (such as \"book\") or ID, from get_structure.")] string typeId,
        [Description("Its name.")] string name,
        [Description("Its description (optional).")] string? description = null,
        [Description("Its date, or the start of its period (optional). " + DateDescription)] string? start = null,
        [Description("The end of its period (optional).")] string? end = null,
        [Description("Put it first among its siblings.")] bool? first = null,
        [Description("Put it before this sibling.")] Guid? beforeItemId = null,
        [Description("Put it after this sibling.")] Guid? afterItemId = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var position = ParsePosition(first, beforeItemId, afterItemId);
        var parent = await RequireWritableAsync(await ItemIdAsync(parentItemId, ct), null, ct);
        var rows = await universes.GetStructureRowsAsync(parent.UniverseId, ct);
        var type = rows.ResolveType(typeId);
        RequirePlace(rows, type, parent);
        var created = await nodes.CreateAsync(parent.NodeId, type, name, position, new NodeDetails(description ?? "", start ?? "", end ?? ""), ct);
        return await CreatedAsync(rows, created, ct);
    });

    [McpServerTool(Name = "edit_item", Destructive = false),
     Description("Changes an item's name, description, dates or tag; what you leave out stays. Fails if it changed since you read it (get_item again).")]
    public Task<AgentItem> EditItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("The revision ID get_item gave.")] Guid expectedRevisionId,
        [Description("The new name; omit to keep it.")] string? name = null,
        [Description("The new description; omit to keep it.")] string? description = null,
        [Description("The new date or period start; omit to keep it, \"\" to clear it. " + DateDescription)] string? start = null,
        [Description("The new period end; omit to keep it, \"\" to clear it.")] string? end = null,
        [Description("The new tag. \"shape\" is Circle, Square, Diamond, TriangleUp, TriangleDown, TriangleRight, TriangleLeft, "
            + "RightTriangleBottomLeft, RightTriangleBottomRight or RightTriangleTopLeft; \"fill\", \"stroke\" and \"background\" are palette "
            + "slots 0-9 (get_item gives the palette; background 0 is no highlight). Omit what stays.")] AgentTagChange? tag = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        var current = await RequireWritableAsync(itemId, expectedRevisionId, ct);
        var newTag = tag is null ? current.Tag : ParseTag(current.Tag, tag);
        await nodes.EditAsync(expectedRevisionId, new NodeEdit(name ?? current.Name, description ?? current.Description, newTag, start, end), ct);
        return await ItemAsync(itemId, null, ct);
    });

    [McpServerTool(Name = "move_item", Destructive = false),
     Description("Moves an item to another parent, or to another place among its siblings. " + PositionDescription)]
    public Task<AgentItem> MoveItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("The revision ID get_item gave.")] Guid expectedRevisionId,
        [Description("The new parent (the current one to reorder).")] Guid newParentItemId,
        [Description("Put it after this sibling.")] Guid? afterItemId = null,
        [Description("Put it first among its siblings.")] bool? first = null,
        [Description("Put it before this sibling.")] Guid? beforeItemId = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var position = ParsePosition(first, beforeItemId, afterItemId);
        itemId = await ItemIdAsync(itemId, ct);
        newParentItemId = await ItemIdAsync(newParentItemId, ct);
        var moving = await RequireWritableAsync(itemId, expectedRevisionId, ct);
        if (newParentItemId != moving.ParentNodeId && await snapshots.GetNodeAsync(newParentItemId, null, ct) is { } target
            && target.UniverseId == moving.UniverseId)
        {
            RequirePlace(await universes.GetStructureRowsAsync(moving.UniverseId, ct), moving.NodeTypeId, target);
        }

        await nodes.MoveAsync(expectedRevisionId, newParentItemId, position, ct);
        return await ItemAsync(itemId, null, ct);
    });

    [McpServerTool(Name = "list_links", ReadOnly = true),
     Description("An item's links to and from other items, with the link IDs edit_link_period and remove_link need.")]
    public Task<AgentLinks> ListLinksAsync(
        [Description("The item.")] Guid itemId,
        [Description(AsOfDescription)] string? asOf = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var at = ParseAsOf(asOf);
        var max = await MaxItemsAsync(ct);
        var links = await LinksAsync(await ItemIdAsync(itemId, ct), at, ct);
        var listed = new List<AgentLink>();
        foreach (var link in links.Take(max))
        {
            listed.Add(await LinkAsync(link, at, ct));
        }

        return new AgentLinks(listed, links.Count > max);
    });

    [McpServerTool(Name = "add_link", Destructive = false),
     Description("Links two items of one universe with a link type from get_structure, whose rules say which item types it joins. A link "
        + "reads from the source to the target (\"forwardLabel\").")]
    public Task<AgentLink> AddLinkAsync(
        [Description("The item the link is from.")] Guid sourceItemId,
        [Description("The item the link is to.")] Guid targetItemId,
        [Description("The link type: its key or ID, from get_structure.")] string linkTypeId,
        [Description("When it starts, on timed link types only (optional). A year, month or day.")] string? start = null,
        [Description("When it ends, on timed link types only (optional).")] string? end = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        // Both ends are in one universe (the service refuses otherwise), so the source's protection is the link's.
        sourceItemId = await ItemIdAsync(sourceItemId, ct);
        targetItemId = await ItemIdAsync(targetItemId, ct);
        var source = await RequireWritableAsync(sourceItemId, null, ct);
        var type = (await universes.GetStructureRowsAsync(source.UniverseId, ct)).ResolveLinkType(linkTypeId);
        return await LinkAsync(await references.AddAsync(sourceItemId, targetItemId, type, start, end, ct), null, ct);
    });

    [McpServerTool(Name = "edit_link_period", Destructive = false),
     Description("Changes when a timed link starts and ends. Both are replaced: pass the one that stays too. The link gets a new ID.")]
    public Task<AgentLink> EditLinkPeriodAsync(
        [Description("An item at either end of the link.")] Guid itemId,
        [Description("The link ID list_links gave.")] Guid linkId,
        [Description("The start: a year, month or day; \"\" for none.")] string start,
        [Description("The end; \"\" for none.")] string end,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        await RequireLinkAsync(itemId, linkId, ct);
        return await LinkAsync(await references.UpdatePeriodAsync(linkId, start, end, ct), null, ct);
    });

    [McpServerTool(Name = "remove_link", Destructive = true), Description("Removes a link. The items stay.")]
    public Task<string> RemoveLinkAsync(
        [Description("An item at either end of the link.")] Guid itemId,
        [Description("The link ID list_links gave.")] Guid linkId,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        await RequireLinkAsync(itemId, linkId, ct);
        await references.RemoveAsync(linkId, ct);
        return "Removed.";
    });

    [McpServerTool(Name = "label_version", Destructive = false),
     Description("Names a version of an item's document (from get_history), replacing any name it has.")]
    public Task<string> LabelVersionAsync(
        [Description("The item.")] Guid itemId,
        [Description("The document revision to name.")] Guid revisionId,
        [Description("The name.")] string label,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var text = label.Trim();
        if (text.Length == 0)
        {
            throw new McpException("Give a label, or use remove_version_label.");
        }

        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        await RequireDocumentRevisionAsync(itemId, revisionId, ct);
        await documents.LabelAsync(revisionId, text, ct);
        return "Labelled.";
    });

    [McpServerTool(Name = "remove_version_label", Destructive = true), Description("Removes the name of a version of an item's document.")]
    public Task<string> RemoveVersionLabelAsync(
        [Description("The item.")] Guid itemId,
        [Description("The document revision whose name to remove.")] Guid revisionId,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        await RequireDocumentRevisionAsync(itemId, revisionId, ct);
        await documents.RemoveLabelAsync(revisionId, ct);
        return "Removed.";
    });

    [McpServerTool(Name = "list_deleted", ReadOnly = true),
     Description("A universe's deleted items that undelete_item can bring back, newest first. What was under one comes back with it.")]
    public Task<AgentDeletedItems> ListDeletedAsync([Description("The universe.")] Guid universeId, CancellationToken ct = default) => RunAsync(async () =>
    {
        var max = await MaxItemsAsync(ct);
        var deleted = (await snapshots.GetDeleteActionsAsync(universeId, ct)).Where(a => !a.IsRestored).ToList();
        var rows = await universes.GetStructureRowsAsync(universeId, ct);
        return new AgentDeletedItems(
            [.. deleted.Take(max).Select(a => new AgentDeletedItem(
                a.NodeId, a.NodeTypeId, rows.TypeName(a.NodeTypeId), a.Name, a.ParentNodeId, a.DeletedAt, a.DeletedByAgent is not null, a.Items.Count))],
            deleted.Count > max);
    });

    [McpServerTool(Name = "save_document", Destructive = true),
     Description("Replaces an item's document text. Fails if someone saved since you read it (read_document again), while a person has it open for "
        + "editing or has unsaved changes to it, or while the universe is protected. A Markdown save also fails if the document has formatting "
        + "Markdown can't hold (alignment, colours, fonts...): read and save it as \"html\" then. The old text stays in its history.")]
    public Task<AgentDocument> SaveDocumentAsync(
        [Description("The item whose document to save.")] Guid itemId,
        [Description("The revision ID read_document gave.")] Guid expectedRevisionId,
        [Description("The whole new text.")] string content,
        [Description("\"markdown\" (default) or \"html\".")] string? format = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var kind = ParseFormat(format, allowText: false);
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        var expected = await RequireDocumentRevisionAsync(itemId, expectedRevisionId, ct);
        if (kind == "markdown" && !DocumentMarkdown.RoundTrips(expected.ContentHtml, cleaner))
        {
            throw new McpException(
                "This document has formatting Markdown can't hold (such as alignment, colours, fonts or merged table cells), which a Markdown "
                + "save would remove. Read it with format \"html\" and save it with format \"html\".");
        }

        await RequireNoDraftAsync(itemId, ct);
        var html = kind == "html" ? content : DocumentMarkdown.ToHtml(content);
        RequireNotOpen(itemId);
        await documents.SaveAsync(expectedRevisionId, html, ct);
        return await DocumentAsync(itemId, kind, null, ct);
    });

    [McpServerTool(Name = "delete_item", Destructive = true),
     Description("Deletes an item and what's under it. It can be undeleted (undelete_item), and its history stays. Fails while a person has a document in it open for editing.")]
    public Task<string> DeleteItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("The revision ID get_item gave.")] Guid expectedRevisionId,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, expectedRevisionId, ct);
        var subtree = await snapshots.GetSubtreeAsync(itemId, null, ct);
        if (subtree.Any(t => presence.IsBeingEdited(t.Node.NodeId)))
        {
            throw new McpException("Someone has a document in this item open for editing. Try again once they've finished.");
        }

        await nodes.DeleteAsync(expectedRevisionId, ct);
        return "Deleted.";
    });

    [McpServerTool(Name = "undelete_item", Destructive = false), Description("Brings back a deleted item.")]
    public Task<AgentItem> UndeleteItemAsync([Description("The item.")] Guid itemId, CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        await nodes.UndeleteAsync(itemId, ct: ct);
        return await ItemAsync(itemId, null, ct);
    });

    [McpServerTool(Name = "restore_document_version", Destructive = true), Description("Makes an earlier version of a document (from get_history) the current one, as a new save.")]
    public Task<AgentDocument> RestoreDocumentVersionAsync(
        [Description("The item.")] Guid itemId,
        [Description("The earlier document revision to bring back.")] Guid revisionId,
        [Description("The current revision ID read_document gave.")] Guid expectedRevisionId,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        itemId = await ItemIdAsync(itemId, ct);
        await RequireWritableAsync(itemId, null, ct);
        await RequireDocumentRevisionAsync(itemId, expectedRevisionId, ct);
        await RequireNoDraftAsync(itemId, ct);
        RequireNotOpen(itemId);
        await documents.RestoreRevisionAsync(revisionId, expectedRevisionId, ct);
        return await DocumentAsync(itemId, null, null, ct);
    });

    private static AgentTreeItem TreeItem(UniverseStructureRows rows, NodeSnapshot node, int depth) =>
        new(node.NodeId, node.ParentNodeId, node.NodeTypeId, rows.TypeName(node.NodeTypeId), node.Name, depth);

    // The data services refuse this too; asked first so the refusal can name the item and say what would work.
    private static void RequirePlace(UniverseStructureRows rows, Guid typeId, NodeSnapshot parent)
    {
        if (rows.NodeTypes.Any(t => t.Id == typeId && !t.IsArchived) && rows.Rule(parent.NodeTypeId, typeId) is null)
        {
            throw rows.Refusal(typeId, parent);
        }
    }

    // The new item, with what was made along with it and whether it looks like a repeat: what a model needs to notice a mistake.
    private async Task<AgentItem> CreatedAsync(UniverseStructureRows rows, NodeSnapshot created, CancellationToken ct)
    {
        var item = await ItemAsync(created.NodeId, null, ct);
        var also = (await snapshots.GetSubtreeAsync(created.NodeId, null, ct))
            .Where(t => t.Depth > 0 && !t.Node.IsDeleted)
            .Select(t => TreeItem(rows, t.Node, t.Depth)).ToList();
        var twin = (await snapshots.GetChildrenAsync(created.ParentNodeId!.Value, null, ct)).FirstOrDefault(n =>
            !n.IsDeleted && n.NodeId != created.NodeId && n.NodeTypeId == created.NodeTypeId
            && string.Equals(n.Name, created.Name, StringComparison.OrdinalIgnoreCase));
        return item with
        {
            AlsoCreated = also.Count > 0 ? also : null,
            Note = twin is null ? null
                : $"There was already a {item.TypeName} named '{twin.Name}' here (item {twin.NodeId}). If you didn't mean to add a second, delete this one.",
        };
    }

    /// <summary>Runs a tool through the checks every agent call gets (<see cref="AgentToolRunner"/>).</summary>
    private Task<T> RunAsync<T>(Func<Task<T>> tool) =>
        runner.RunAsync(tool, _ => "You can't do that here: the universe isn't open to agents, or your role there doesn't allow it.");

    /// <summary>The links from and to the item, those from it first.</summary>
    private async Task<IReadOnlyList<ReferenceSnapshot>> LinksAsync(Guid itemId, DateTime? at, CancellationToken ct) =>
        [.. await references.GetOutgoingAsync(itemId, at, ct), .. await references.GetIncomingAsync(itemId, at, ct)];

    /// <summary>Refused unless the link is a live one of this item, the one whose universe was checked.</summary>
    private async Task RequireLinkAsync(Guid itemId, Guid linkId, CancellationToken ct)
    {
        if (!(await LinksAsync(itemId, null, ct)).Any(l => l.Id == linkId))
        {
            throw new McpException("That isn't a current link of this item. List them again (list_links).");
        }
    }

    private async Task<AgentLink> LinkAsync(ReferenceSnapshot link, DateTime? at, CancellationToken ct)
    {
        var source = await snapshots.GetNodeAsync(link.SourceNodeId, at, ct);
        var target = await snapshots.GetNodeAsync(link.TargetNodeId, at, ct);
        return new AgentLink(
            link.Id, link.ReferenceTypeId, link.SourceNodeId, source?.Name ?? "", link.TargetNodeId, target?.Name ?? "", link.Start, link.End);
    }

    private static NodePosition ParsePosition(bool? first, Guid? before, Guid? after)
    {
        if ((first == true ? 1 : 0) + (before is null ? 0 : 1) + (after is null ? 0 : 1) > 1)
        {
            throw new McpException(PositionDescription);
        }

        return first == true ? NodePosition.First
            : before is { } b ? NodePosition.Before(b)
            : after is { } a ? NodePosition.After(a)
            : NodePosition.Last;
    }

    private static Tag ParseTag(Tag current, AgentTagChange change)
    {
        var shape = current.Shape;
        // A number would parse too, and could name no shape at all.
        if (change.Shape is { } name && (!Enum.TryParse(name, ignoreCase: true, out shape) || !Enum.IsDefined(shape) || char.IsAsciiDigit(name.TrimStart()[0])))
        {
            throw new McpException($"The shape is one of: {string.Join(", ", Enum.GetNames<TagShape>())}.");
        }

        static int Slot(int? slot, int kept) => (slot ?? kept) is >= 0 and < Tag.SlotCount and var s
            ? s
            : throw new McpException($"A tag color is a palette slot, 0 to {Tag.SlotCount - 1}.");

        return new Tag(shape, Slot(change.Fill, current.Fill), Slot(change.Stroke, current.Stroke), Slot(change.Background, current.Background));
    }

    private Task<int> MaxItemsAsync(CancellationToken ct = default) => serverSettings.GetNumberAsync(ServerSettingKeys.AgentMaxItems, ct);

    /// <summary>
    /// The item an agent meant by an ID. A small model often passes a universe's ID where an item's is wanted (W-14.13): when the ID is
    /// no item but one of the universes the agent can use, that universe's root item is meant. The root keeps its protections, so this
    /// only saves the agent a wrong "no such item" answer. Any other ID is returned as it is, for the tool's own checks to refuse.
    /// </summary>
    private async Task<Guid> ItemIdAsync(Guid id, CancellationToken ct)
    {
        try
        {
            if (await snapshots.GetNodeAsync(id, null, ct) is not null)
            {
                return id;
            }
        }
        catch (DataException e) when (e.Code == DataErrorCode.NotFound)
        {
            // No item has this ID: it may be a universe's.
        }

        return (await universes.ListAsync(ct: ct)).FirstOrDefault(u => u.Id == id) is { } universe ? universe.RootNodeId : id;
    }

    /// <summary>
    /// The item, if agents may write to its universe now: refused while the universe is protected (F-05), which only a person can unlock.
    /// With <paramref name="expectedRevisionId"/>, also refused unless that is the item's current revision: the write goes to the item the
    /// revision belongs to, so it must be the item checked here.
    /// </summary>
    private async Task<NodeSnapshot> RequireWritableAsync(Guid itemId, Guid? expectedRevisionId, CancellationToken ct = default)
    {
        var node = await snapshots.GetNodeAsync(itemId, null, ct) ?? throw new McpException($"There is no item {itemId}.");
        var values = await settings.GetSettingsAsync(node.UniverseId, ct: ct);
        if (values.GetValueOrDefault(UniverseSettingKeys.IsProtected) == "true")
        {
            throw new McpException("This universe is protected: agents can't change it. Its owner can turn protection off.");
        }

        if (expectedRevisionId is { } expected && expected != node.RevisionId)
        {
            throw new McpException("That isn't this item's current revision: it changed since you read it, or the revision is another item's. Read it again (get_item).");
        }

        return node;
    }

    /// <summary>The document revision the agent read, refused unless it is this item's: the save goes to the revision's document.</summary>
    private async Task<DocumentSnapshot> RequireDocumentRevisionAsync(Guid itemId, Guid revisionId, CancellationToken ct)
    {
        var revision = await documents.GetRevisionAsync(revisionId, ct);
        return revision.NodeId == itemId
            ? revision
            : throw new McpException("That revision isn't this item's document. Read the document again (read_document).");
    }

    /// <summary>
    /// Refused while the token's user has a draft of the document (W-14.5): an agent acts as its user, so its save would leave their
    /// unsaved text based on an old revision. Drafts are private (row-level security), so other people's drafts can't be seen here; their
    /// drafts survive any save and show as out of date to them.
    /// </summary>
    private async Task RequireNoDraftAsync(Guid itemId, CancellationToken ct)
    {
        if (await documents.GetAutoSaveAsync(itemId, ct) is not null)
        {
            throw new McpException("A person has unsaved changes to this document. Try again once they've saved or discarded them.");
        }
    }

    private void RequireNotOpen(Guid itemId)
    {
        if (presence.IsBeingEdited(itemId))
        {
            throw new McpException("Someone has this document open for editing. Try again once they've finished.");
        }
    }

    /// <summary>An as-of time. It must say its offset: a time without one would be read in the server's zone, which the agent can't know.</summary>
    private static DateTime? ParseAsOf(string? asOf)
    {
        if (string.IsNullOrWhiteSpace(asOf))
        {
            return null;
        }

        var text = asOf.Trim();
        if (!ExplicitOffset().IsMatch(text)
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
        {
            throw new McpException("asOf must be an ISO 8601 time with \"Z\" or an offset, such as 2026-12-18T10:00:00Z: a time without one could be in any time zone.");
        }

        return value.UtcDateTime;
    }

    private static string ParseFormat(string? format, bool allowText) => (format ?? "markdown").Trim().ToLowerInvariant() switch
    {
        "" or "markdown" or "md" => "markdown",
        "html" => "html",
        "text" when allowText => "text",
        _ => throw new McpException(allowText ? "The format is markdown, html or text." : "The format is markdown or html."),
    };

    [GeneratedRegex(@"T.*(?:[Zz]|[+-][0-9]{2}:?[0-9]{2})$")]
    private static partial Regex ExplicitOffset();
}
