using ReunionLiterary.Core.Structures;
using ReunionLiterary.Core.Tags;

namespace ReunionLiterary.Data.Services;

// A universe's whole history, ready for ImportService to write (W-07, Appendix B). Built by an
// importer from another format (the .trw3 importer, later re-upload, W-13.3). Nodes are named by
// importer-chosen keys (e.g. "scenes:12"), never by database IDs. Every time is UTC, truncated to
// microseconds (UtcTime.Truncate), and strictly increasing within each chain.

/// <summary>
/// A universe to create with its full history. <c>Name</c> and <c>Description</c> go on the root
/// node; <c>Structure</c> is the configuration, whose <c>SystemKey</c>s the nodes and references use;
/// <c>CreatedAt</c> is the universe's and root's creation time, at or before every other time in the
/// import; <c>TemplateId</c> is recorded as <c>CreatedFromTemplateId</c>, for information only.
/// </summary>
public sealed record HistoryImport(
    string Name,
    string Description,
    UniverseStructure Structure,
    DateTime CreatedAt,
    Guid? TemplateId,
    IReadOnlyList<ImportedNode> Nodes,
    IReadOnlyList<ImportedReference> References);

/// <summary>
/// One node with its metadata history and, for document types, its content history. <c>Key</c> is
/// unique within the import; <c>TypeSystemKey</c> is the node type's <c>SystemKey</c> (never the
/// universe root's); <c>Sort</c> is the node's sort key (A.6), used in every revision.
/// <c>Revisions</c> are oldest first, at least one, and the first one's time is the node's creation
/// time. <c>Documents</c> are oldest first and only for types with a document; if there are none,
/// an empty document is created with the node, as a normal create does.
/// </summary>
public sealed record ImportedNode(
    string Key,
    string TypeSystemKey,
    string Sort,
    IReadOnlyList<ImportedNodeRevision> Revisions,
    IReadOnlyList<ImportedDocumentRevision> Documents);

/// <summary>
/// One metadata revision. <c>ParentKey</c> is the parent node's key, or null for the universe root;
/// <c>IsDeleted</c> makes it a tombstone (A.4 "Delete node").
/// </summary>
public sealed record ImportedNodeRevision(
    DateTime ValidFrom, string? ParentKey, string Name, string Description, Tag Tag, bool IsDeleted);

/// <summary>
/// One document revision. The HTML is cleaned like a save before it's stored (F-41.3). <c>Labels</c>
/// is the revision's label history (F-47.2), oldest first, each change at or after <c>ValidFrom</c>.
/// </summary>
public sealed record ImportedDocumentRevision(DateTime ValidFrom, string Html, IReadOnlyList<ImportedLabelChange> Labels);

/// <summary>A label set on a document revision at <c>At</c>, or removed when <c>Text</c> is null.</summary>
public sealed record ImportedLabelChange(DateTime At, string? Text);

/// <summary>One lifetime of a link: from <c>ValidFrom</c> until <c>ValidTo</c>, or still live when that's null.</summary>
public sealed record ImportedReference(
    string SourceKey, string TargetKey, string ReferenceTypeSystemKey, DateTime ValidFrom, DateTime? ValidTo);

/// <summary>The imported universe, and the node ID each import key became.</summary>
public sealed record ImportResult(UniverseSummary Universe, IReadOnlyDictionary<string, Guid> NodeIds);
