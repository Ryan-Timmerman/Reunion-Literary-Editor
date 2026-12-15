using ReunionLiterary.Core.Structures;

namespace ReunionLiterary.Core.Manuscripts;

/// <summary>
/// A node of a manuscript's tree as the builder needs it (F-17): where it is, its type's manuscript role, and its document if it has one.
/// <c>Words</c> is the stored word count of <c>Html</c> (R-13); it is only added up, never counted again.
/// </summary>
public sealed record ManuscriptSource(Guid Id, Guid? ParentId, string Name, ManuscriptRole Role, string Html = "", int Words = 0);

/// <summary>A run of text with the same look.</summary>
public sealed record ManuscriptRun(string Text, bool Bold = false, bool Italic = false, bool Underline = false);

/// <summary>One paragraph of the story: what a manuscript indents and double-spaces.</summary>
public sealed record ManuscriptParagraph(IReadOnlyList<ManuscriptRun> Runs)
{
    public string Text => string.Concat(Runs.Select(r => r.Text));
}

/// <summary>The paragraphs of one section; sections of a chapter are separated by a centered "#" (F-17.3).</summary>
public sealed record ManuscriptSection(IReadOnlyList<ManuscriptParagraph> Paragraphs);

/// <summary>A chapter starts on a new page. <see cref="Number"/> is null for text that sits outside any chapter, which has no heading.</summary>
public sealed record ManuscriptChapter(int? Number, string Name, IReadOnlyList<ManuscriptSection> Sections);

/// <summary>A manuscript ready to be written to a file or the clipboard (F-17, F-46.4).</summary>
public sealed record Manuscript(string Title, string Author, int Words, IReadOnlyList<ManuscriptChapter> Chapters)
{
    /// <summary>The title page's "about 61,500 words" (F-17.2).</summary>
    public string ApproximateWords => ManuscriptTypography.ApproximateWords(Words, System.Globalization.CultureInfo.InvariantCulture);
}
