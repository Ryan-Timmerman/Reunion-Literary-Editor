using HtmlAgilityPack;

namespace ReunionLiterary.Importer;

/// <summary>
/// TRWEdit3's statistics word count (<c>DocumentStatistics.GetHtmlWordCount</c>), reproduced for the
/// import report only. It splits each text node on the space character and counts pieces starting with a
/// letter, so it's lower than <c>WordCounter</c> (R-13) on real text. Never use it for stored counts.
/// </summary>
public static class LegacyWordCounter
{
    public static int Count(string? html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return 0;
        }

        var document = new HtmlDocument();
        document.LoadHtml(html);
        var texts = document.DocumentNode.SelectNodes("//text()");
        if (texts is null)
        {
            return 0;
        }

        return texts.Sum(node => node.InnerText.Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(piece => char.IsLetter(piece[0])));
    }
}
