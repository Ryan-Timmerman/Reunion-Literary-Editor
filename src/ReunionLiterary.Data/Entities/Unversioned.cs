namespace ReunionLiterary.Data.Entities;

/// <summary><c>DocumentAutoSaves</c>: one private draft per user per document (F-44, F-90).</summary>
public class DocumentAutoSave
{
    public Guid Id { get; set; }
    public Guid NodeId { get; set; }
    public Guid UniverseId { get; set; }
    public Guid UserId { get; set; }

    /// <summary>The saved revision the draft started from.</summary>
    public Guid BaseDocumentRevisionId { get; set; }

    /// <summary>Content column.</summary>
    public required string ContentHtml { get; set; }

    public int WordCount { get; set; }
    public DateTime SavedAt { get; set; }
}

/// <summary><c>UserPreferences</c>: per user, outside any universe.</summary>
public class UserPreference
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public required string Key { get; set; }
    public required string Value { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary><c>UniverseTemplates</c>: global, not part of any universe (F-110, A.12).</summary>
public class UniverseTemplate
{
    public Guid Id { get; set; }

    /// <summary>Stable key for built-ins; null for admin-made templates.</summary>
    public string? Key { get; set; }

    public required string Name { get; set; }
    public required string Description { get; set; }
    public bool IsBuiltIn { get; set; }
    public bool IsArchived { get; set; }

    /// <summary>A serialized <c>UniverseStructure</c>.</summary>
    public required string Definition { get; set; }

    public int DefinitionVersion { get; set; }
    public Guid? SourceUniverseId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
}
