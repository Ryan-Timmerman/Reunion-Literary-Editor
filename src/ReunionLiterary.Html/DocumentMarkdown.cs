using Markdig;

namespace ReunionLiterary.Html;

/// <summary>
/// Markdown for agents (W-14.5): documents are stored as HTML, and agents read and write Markdown by default. Markdown goes in through
/// Markdig and then, like any save, through <see cref="DocumentHtmlCleaner"/>; HTML comes out through ReverseMarkdown. Raw HTML inside
/// Markdown is not passed through (an agent that wants HTML sends HTML).
/// </summary>
public static class DocumentMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UseEmphasisExtras().UsePipeTables().DisableHtml().Build();

    /// <summary>Markdown to HTML. The caller still cleans it (the save does).</summary>
    public static string ToHtml(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        return Markdown.ToHtml(markdown, Pipeline).Trim();
    }

    /// <summary>A document's HTML as Markdown. Elements Markdown can't express keep their text.</summary>
    public static string FromHtml(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var config = new ReverseMarkdown.Config { GithubFlavored = true };
        config.Tags.Unknown = ReverseMarkdown.Config.UnknownTagsOption.Bypass;
        config.Formatting.RemoveComments = true;
        config.Links.SmartHref = true;
        var converter = new ReverseMarkdown.Converter(config);
        return converter.Convert(html).Trim();
    }
}
