namespace ReunionLiterary.Core.Protection;

/// <summary>
/// The one seam for content columns (A.13 rule 1): <c>NodeRevisions.Name</c> / <c>Description</c>,
/// <c>DocumentRevisions.ContentHtml</c> / <c>PlainText</c>, <c>DocumentVersionTags.Text</c> and
/// <c>DocumentAutoSaves.ContentHtml</c>. Data services call it on every write and every read of
/// those columns, with the row's universe. It isn't an EF value converter, because converters are
/// synchronous and can't tell which universe's key to use (rule 2).
/// Until F-112, <see cref="PassThroughContentProtector"/> returns values unchanged.
/// </summary>
public interface IContentProtector
{
    /// <summary>The value to store for <paramref name="plaintext"/>.</summary>
    string Protect(Guid universeId, string plaintext);

    /// <summary>The plaintext for a stored value.</summary>
    string Unprotect(Guid universeId, string stored);
}

/// <summary>Stores content as it is. Used until encrypted universes exist (F-112).</summary>
public sealed class PassThroughContentProtector : IContentProtector
{
    public string Protect(Guid universeId, string plaintext) => plaintext;

    public string Unprotect(Guid universeId, string stored) => stored;
}
