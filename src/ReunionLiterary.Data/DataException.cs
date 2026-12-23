using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Data;

/// <summary>Why a write was refused.</summary>
public enum DataErrorCode
{
    /// <summary>A row the caller expected doesn't exist (or isn't visible).</summary>
    NotFound,

    /// <summary>The row changed since the caller read it (R-04): reload and retry.</summary>
    Conflict,

    /// <summary>The parent's type doesn't allow the child's type (A.4 "Create node", "Move").</summary>
    ChildNotAllowed,

    /// <summary>The parent already has <c>MaxChildren</c> children of that type.</summary>
    TooManyChildren,

    /// <summary>The delete would leave the parent below <c>MinChildren</c>.</summary>
    TooFewChildren,

    /// <summary>A move would make a node its own ancestor.</summary>
    Cycle,

    /// <summary>The node is deleted, or the operation needs a deleted node and it isn't.</summary>
    Deleted,

    /// <summary>The reference type's rules don't allow this source and target.</summary>
    ReferenceNotAllowed,

    /// <summary>The same live reference already exists.</summary>
    DuplicateReference,

    /// <summary>The structure failed validation (A.12).</summary>
    InvalidStructure,

    /// <summary>Anything else the caller got wrong (e.g. a node type without documents).</summary>
    Invalid,
}

/// <summary>A write rule (A.4) refused an operation. The message is safe to show: it never contains content (A.13 rule 8).</summary>
public sealed class DataException : Exception
{
    /// <summary>Refuses text the database can't hold (<see cref="StorableText"/>), with a message that says what to do and not what it was.</summary>
    internal static void EnsureStorable(string? text)
    {
        if (!StorableText.IsStorable(text))
        {
            throw new DataException(DataErrorCode.Invalid,
                "The text contains an invisible character that can't be saved. Delete the text and type it again instead of pasting it.");
        }
    }

    public DataException()
    {
    }

    public DataException(string message)
        : base(message)
    {
    }

    public DataException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DataException(DataErrorCode code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    public DataErrorCode Code { get; }
}
