namespace ReunionLiterary.Importer.Legacy;

// TRWEdit3's v3 tables as read from a file (Appendix B.2, B.3). Every table is append-only: `Id` is the
// row (revision) ID, `LogicalId` the object's ID, unique only within its table. Times are UTC,
// truncated to microseconds.

/// <summary>The legacy object tables, in parent-before-child order.</summary>
public enum LegacyTable
{
    Series,
    Books,
    Chapters,
    Scenes,
    Concepts,
    Scratchpads,
}

/// <summary>A row of <c>series</c>, <c>books</c>, <c>chapters</c>, <c>scenes</c>, <c>concepts</c> or <c>scratchpads</c>.</summary>
/// <remarks><c>ParentId</c> is the parent's logical ID (books → series, chapters → books, scenes → chapters); null for top-level tables.</remarks>
public sealed record LegacyObjectRow(
    LegacyTable Table, long Id, long LogicalId, long? ParentId, string Name, string Description, int Tag, long Sort, DateTime EditTime, bool Active, int ConceptType);

/// <summary>A row of one of the <c>…DocMap</c> tables: which object owns a document, and the document's name.</summary>
public sealed record LegacyDocMapRow(
    LegacyTable Owner, long Id, long OwnerId, long DocumentsId, int Purpose, string DocName, long Sort, DateTime EditTime, bool Active);

/// <summary>A document revision (<c>documents</c> joined with <c>document_search</c> for its HTML).</summary>
public sealed record LegacyDocumentRow(long Id, long DocumentsId, DateTime EditTime, string Html);

/// <summary>A row of <c>docVersionTags</c>: a label on one document revision (<c>DocumentRowId</c> = <c>documents.id</c>).</summary>
public sealed record LegacyVersionTagRow(long Id, long DocumentRowId, string Text, DateTime EditTime, bool Active);

/// <summary>What a cross-reference points at: an object, or a document (then <c>LogicalId</c> is its <c>documentsId</c>).</summary>
public sealed record LegacyTarget(LegacyTable Table, long LogicalId, bool IsDocument);

/// <summary>A row of <c>crossReferences</c>. <c>Target</c> is null when the row names no target or more than one.</summary>
public sealed record LegacyCrossReferenceRow(long Id, long DocumentsId, LegacyTarget? Target, DateTime EditTime, bool Active);

/// <summary>A row of <c>conceptBookLink</c>.</summary>
public sealed record LegacyConceptBookLinkRow(long Id, long ConceptsId, long BooksId, DateTime EditTime, bool Active);

/// <summary>Everything the importer reads from one file.</summary>
public sealed record LegacyUniverse(
    string SchemaVersion,
    bool IsEncrypted,
    IReadOnlyDictionary<string, string> DbInfo,
    IReadOnlyDictionary<string, string> AppStyles,
    IReadOnlyList<LegacyObjectRow> Objects,
    IReadOnlyList<LegacyDocMapRow> DocMaps,
    IReadOnlyList<LegacyDocumentRow> Documents,
    IReadOnlyList<LegacyVersionTagRow> VersionTags,
    IReadOnlyList<LegacyCrossReferenceRow> CrossReferences,
    IReadOnlyList<LegacyConceptBookLinkRow> ConceptBookLinks,
    int AutoSaveCount);
