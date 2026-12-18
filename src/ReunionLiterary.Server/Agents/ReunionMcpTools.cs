using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ReunionLiterary.Core.Access;
using ReunionLiterary.Core.Structures;
using ReunionLiterary.Data;
using ReunionLiterary.Data.Services;
using ReunionLiterary.Html;

namespace ReunionLiterary.Server.Agents;

// What the tools return. Plain records, serialized as JSON for the agent; IDs are what the agent passes back.

public sealed record AgentUniverse(Guid Id, string Name, string Description, string Role, Guid RootItemId);

public sealed record AgentItemType(Guid Id, string Name, bool HasDocument, IReadOnlyList<Guid> AllowedChildTypeIds);

public sealed record AgentStructure(Guid UniverseId, IReadOnlyList<AgentItemType> ItemTypes);

public sealed record AgentTreeItem(Guid Id, Guid? ParentId, Guid TypeId, string Name, int Depth);

public sealed record AgentTree(IReadOnlyList<AgentTreeItem> Items, bool Truncated);

public sealed record AgentItem(
    Guid Id, Guid UniverseId, Guid? ParentId, Guid TypeId, string Name, string Description, bool IsDeleted, Guid RevisionId,
    DateTime ChangedAt, bool ChangedByAgent, Guid? DocumentRevisionId, int? DocumentWords);

public sealed record AgentDocument(Guid ItemId, Guid RevisionId, string Format, string Content, int Words, DateTime SavedAt, bool SavedByAgent);

public sealed record AgentSearchHit(Guid ItemId, string ItemName, string Kind, string Excerpt, bool IsDeleted);

public sealed record AgentSearchResults(IReadOnlyList<AgentSearchHit> Hits, int TotalDocuments, int TotalNames, string? Note);

public sealed record AgentRevision(Guid RevisionId, string Kind, DateTime At, Guid EditedBy, bool ByAgent, string? Name, int? Words);

/// <summary>
/// The MCP tools (W-14.4): thin wrappers over the data services, which check access (capped at Editor for agents), write history and keep
/// the search index, exactly as for a person. The tools add only what is about agents: the call limit, Markdown, and refusing writes while
/// a person is editing the document or the universe is protected (W-14.5). Not offered: sharing, ownership, admin, structure, exports.
/// </summary>
[McpServerToolType]
public sealed class ReunionMcpTools(
    UniverseService universes,
    SnapshotService snapshots,
    NodeService nodes,
    DocumentService documents,
    SearchService search,
    SettingsService settings,
    ServerSettingsService serverSettings,
    IDocumentPresence presence,
    AgentRateLimiter limiter,
    ICurrentUser currentUser,
    IServiceProvider services)
{
    private const string FormatDescription = "\"markdown\" (default), \"html\" or \"text\" (plain text, read only).";

    [McpServerTool(Name = "list_universes", ReadOnly = true), Description("The universes (writing projects) you can use, with your role in each.")]
    public Task<IReadOnlyList<AgentUniverse>> ListUniversesAsync(CancellationToken ct = default) => RunAsync<IReadOnlyList<AgentUniverse>>(async () =>
        [.. (await universes.ListAsync(ct: ct)).Select(u => new AgentUniverse(u.Id, u.Name, u.Description, u.Role.ToString(), u.RootNodeId))]);

    [McpServerTool(Name = "get_structure", ReadOnly = true),
     Description("A universe's item types (books, chapters, characters, documents...) and which types each may contain. Use the type IDs with create_item.")]
    public Task<AgentStructure> GetStructureAsync([Description("The universe.")] Guid universeId, CancellationToken ct = default) => RunAsync(async () =>
    {
        var rows = await universes.GetStructureRowsAsync(universeId, ct);
        var live = rows.NodeTypes.Where(t => !t.IsArchived).ToList();
        return new AgentStructure(universeId, [.. live.Select(t => new AgentItemType(
            t.Id, t.Name, t.HasDocument,
            [.. rows.ChildRules.Where(r => r.ParentNodeTypeId == t.Id && !r.IsArchived).Select(r => r.ChildNodeTypeId)]))]);
    });

    [McpServerTool(Name = "get_tree", ReadOnly = true),
     Description("The items under an item (a universe's root item for all of it), in order, with their depth. Deleted items are left out.")]
    public Task<AgentTree> GetTreeAsync(
        [Description("The item to start from.")] Guid itemId,
        [Description("How many levels down (default all).")] int? maxDepth = null,
        [Description("Read the tree as it was at this time (ISO 8601); omit for now.")] DateTimeOffset? asOf = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var max = await MaxItemsAsync(ct);
        var rows = (await snapshots.GetSubtreeAsync(itemId, asOf?.UtcDateTime, ct))
            .Where(t => !t.Node.IsDeleted && (maxDepth is not { } d || t.Depth <= d)).ToList();
        return new AgentTree(
            [.. rows.Take(max).Select(t => new AgentTreeItem(t.Node.NodeId, t.Node.ParentNodeId, t.Node.NodeTypeId, t.Node.Name, t.Depth))],
            rows.Count > max);
    });

    [McpServerTool(Name = "get_item", ReadOnly = true),
     Description("One item: name, description, type, and its revision ID (needed to edit, move or delete it) and its document's revision ID if it has one.")]
    public Task<AgentItem> GetItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("Read it as it was at this time (ISO 8601); omit for now.")] DateTimeOffset? asOf = null,
        CancellationToken ct = default) => RunAsync(() => ItemAsync(itemId, asOf, ct));

    private async Task<AgentItem> ItemAsync(Guid itemId, DateTimeOffset? asOf, CancellationToken ct)
    {
        var node = await snapshots.GetNodeAsync(itemId, asOf?.UtcDateTime, ct) ?? throw new McpException($"There is no item {itemId} at that time.");
        var document = await documents.GetAsync(itemId, asOf?.UtcDateTime, ct);
        return new AgentItem(
            node.NodeId, node.UniverseId, node.ParentNodeId, node.NodeTypeId, node.Name, node.Description, node.IsDeleted, node.RevisionId,
            node.ValidFrom, node.AgentTokenId is not null, document?.RevisionId, document?.WordCount);
    }

    [McpServerTool(Name = "read_document", ReadOnly = true),
     Description("An item's document text, with the revision ID that save_document needs.")]
    public Task<AgentDocument> ReadDocumentAsync(
        [Description("The item whose document to read.")] Guid itemId,
        [Description(FormatDescription)] string? format = null,
        [Description("Read it as it was at this time (ISO 8601); omit for now.")] DateTimeOffset? asOf = null,
        CancellationToken ct = default) => RunAsync(() => DocumentAsync(itemId, format, asOf, ct));

    private async Task<AgentDocument> DocumentAsync(Guid itemId, string? format, DateTimeOffset? asOf, CancellationToken ct)
    {
        var kind = ParseFormat(format, allowText: true);
        var document = await documents.GetAsync(itemId, asOf?.UtcDateTime, ct) ?? throw new McpException("That item has no document.");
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

    [McpServerTool(Name = "get_history", ReadOnly = true), Description("An item's changes, newest first: its name and place, and its document's saves.")]
    public Task<IReadOnlyList<AgentRevision>> GetHistoryAsync([Description("The item.")] Guid itemId, CancellationToken ct = default) => RunAsync<IReadOnlyList<AgentRevision>>(async () =>
    {
        var max = await MaxItemsAsync(ct);
        var item = (await snapshots.GetHistoryAsync(itemId, ct))
            .Select(n => new AgentRevision(n.RevisionId, n.IsDeleted ? "deleted" : "item", n.ValidFrom, n.EditedBy, n.AgentTokenId is not null, n.Name, null));
        var text = (await documents.GetHistoryAsync(itemId, ct))
            .Select(d => new AgentRevision(d.RevisionId, "document", d.ValidFrom, d.EditedBy, d.AgentTokenId is not null, null, d.WordCount));
        return [.. item.Concat(text).OrderByDescending(r => r.At).Take(max)];
    });

    [McpServerTool(Name = "create_item", Destructive = false),
     Description("Adds an item (a chapter, a character, a document...) at the end of a parent item. get_structure says which types a parent may hold.")]
    public Task<AgentItem> CreateItemAsync(
        [Description("The parent item.")] Guid parentItemId,
        [Description("The item type, from get_structure.")] Guid typeId,
        [Description("Its name.")] string name,
        [Description("Its description (optional).")] string? description = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var parent = await RequireWritableAsync(parentItemId, ct);
        var created = await nodes.CreateAsync(parent.NodeId, typeId, name, NodePosition.Last, ct);
        if (!string.IsNullOrEmpty(description))
        {
            await nodes.EditAsync(created.RevisionId, new NodeEdit(created.Name, description, created.Tag, created.Start, created.End), ct);
        }

        return await ItemAsync(created.NodeId, null, ct);
    });

    [McpServerTool(Name = "edit_item", Destructive = false), Description("Renames an item or changes its description. Fails if it changed since you read it (get_item again).")]
    public Task<AgentItem> EditItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("The revision ID get_item gave.")] Guid expectedRevisionId,
        [Description("The new name; omit to keep it.")] string? name = null,
        [Description("The new description; omit to keep it.")] string? description = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var current = await RequireWritableAsync(itemId, ct);
        await nodes.EditAsync(expectedRevisionId, new NodeEdit(name ?? current.Name, description ?? current.Description, current.Tag, current.Start, current.End), ct);
        return await ItemAsync(itemId, null, ct);
    });

    [McpServerTool(Name = "move_item", Destructive = false), Description("Moves an item to another parent, or to another place among its siblings.")]
    public Task<AgentItem> MoveItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("The revision ID get_item gave.")] Guid expectedRevisionId,
        [Description("The new parent (the current one to reorder).")] Guid newParentItemId,
        [Description("Put it after this sibling; omit to put it last.")] Guid? afterItemId = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        await RequireWritableAsync(itemId, ct);
        await nodes.MoveAsync(expectedRevisionId, newParentItemId, afterItemId is { } after ? NodePosition.After(after) : NodePosition.Last, ct);
        return await ItemAsync(itemId, null, ct);
    });

    [McpServerTool(Name = "save_document", Destructive = true),
     Description("Replaces an item's document text. Fails if someone saved since you read it (read_document again), while a person has it open for editing, or while the universe is protected. The old text stays in its history.")]
    public Task<AgentDocument> SaveDocumentAsync(
        [Description("The item whose document to save.")] Guid itemId,
        [Description("The revision ID read_document gave.")] Guid expectedRevisionId,
        [Description("The whole new text.")] string content,
        [Description("\"markdown\" (default) or \"html\".")] string? format = null,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        var kind = ParseFormat(format, allowText: false);
        await RequireWritableAsync(itemId, ct);
        if (presence.IsBeingEdited(itemId))
        {
            throw new McpException("Someone has this document open for editing. Try again once they've finished.");
        }

        var html = kind == "html" ? content : DocumentMarkdown.ToHtml(content);
        await documents.SaveAsync(expectedRevisionId, html, ct);
        return await DocumentAsync(itemId, kind, null, ct);
    });

    [McpServerTool(Name = "delete_item", Destructive = true), Description("Deletes an item and what's under it. It can be undeleted (undelete_item), and its history stays.")]
    public Task<string> DeleteItemAsync(
        [Description("The item.")] Guid itemId,
        [Description("The revision ID get_item gave.")] Guid expectedRevisionId,
        CancellationToken ct = default) => RunAsync(async () =>
    {
        await RequireWritableAsync(itemId, ct);
        await nodes.DeleteAsync(expectedRevisionId, ct);
        return "Deleted.";
    });

    [McpServerTool(Name = "undelete_item", Destructive = false), Description("Brings back a deleted item.")]
    public Task<AgentItem> UndeleteItemAsync([Description("The item.")] Guid itemId, CancellationToken ct = default) => RunAsync(async () =>
    {
        await RequireWritableAsync(itemId, ct);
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
        await RequireWritableAsync(itemId, ct);
        if (presence.IsBeingEdited(itemId))
        {
            throw new McpException("Someone has this document open for editing. Try again once they've finished.");
        }

        await documents.RestoreRevisionAsync(revisionId, expectedRevisionId, ct);
        return await DocumentAsync(itemId, null, null, ct);
    });

    /// <summary>The agent of this request; the endpoint only lets agents in, so this is never null there.</summary>
    private AgentCurrentUser Agent => AgentCurrentUser.FromRequest(services) ?? throw new McpException("Sign in with an agent token.");

    /// <summary>Runs a tool: counts it against the token's limit and turns refusals into messages the agent can act on.</summary>
    private async Task<T> RunAsync<T>(Func<Task<T>> tool)
    {
        // Fail closed: the data services must act as this request's agent (capped, stamped), never as a person the scope resolved first.
        var agent = Agent;
        if (currentUser.AgentTokenId != agent.AgentTokenId || currentUser.UserId != agent.UserId || currentUser.IsServerAdmin)
        {
            throw new InvalidOperationException("The data services aren't acting as this request's agent.");
        }

        if (!await limiter.TryTakeAsync(agent.AgentTokenId!.Value, () => serverSettings.GetNumberAsync(ServerSettingKeys.AgentCallsPerMinute)))
        {
            throw new McpException("Too many calls this minute. Wait a moment and try again.");
        }

        try
        {
            return await tool();
        }
        catch (UniverseAccessDeniedException)
        {
            throw new McpException("You can't do that here: the universe isn't open to agents, or your role there doesn't allow it.");
        }
        catch (DataException ex)
        {
            throw new McpException(ex.Message);
        }

    }

    private Task<int> MaxItemsAsync(CancellationToken ct = default) => serverSettings.GetNumberAsync(ServerSettingKeys.AgentMaxItems, ct);

    /// <summary>The item, if agents may write to its universe now: refused while the universe is protected (F-05), which only a person can unlock.</summary>
    private async Task<NodeSnapshot> RequireWritableAsync(Guid itemId, CancellationToken ct = default)
    {
        var node = await snapshots.GetNodeAsync(itemId, null, ct) ?? throw new McpException($"There is no item {itemId}.");
        var values = await settings.GetSettingsAsync(node.UniverseId, ct: ct);
        if (values.GetValueOrDefault(UniverseSettingKeys.IsProtected) == "true")
        {
            throw new McpException("This universe is protected: agents can't change it. Its owner can turn protection off.");
        }

        return node;
    }

    private static string ParseFormat(string? format, bool allowText) => (format ?? "markdown").Trim().ToLowerInvariant() switch
    {
        "" or "markdown" or "md" => "markdown",
        "html" => "html",
        "text" when allowText => "text",
        _ => throw new McpException(allowText ? "The format is markdown, html or text." : "The format is markdown or html."),
    };
}
