using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;
using ReunionLiterary.Core.Text;

namespace ReunionLiterary.Html;

/// <summary>
/// The document HTML pipeline (F-41.3, W-07.6): every document save, draft and import goes through
/// it before the HTML is stored. Register it as the host's <see cref="IHtmlCleaner"/>.
/// </summary>
/// <remarks>
/// Steps, in order:
/// <list type="number">
/// <item>Drop characters the database can't hold (<see cref="StorableText"/>): invisible, and no reason to refuse a save.</item>
/// <item>Keep only the body of a full document.</item>
/// <item>Remove elements whose content is never text (<c>script</c>, <c>style</c>, <c>iframe</c>, …), with their content.</item>
/// <item>Normalize old markup: <c>&lt;font&gt;</c> becomes a <c>&lt;span&gt;</c> with the same styles;
/// spans without attributes are unwrapped; a <c>&lt;br&gt;</c> that ends a block after text is removed
/// (WebKit adds one after editing, and it never shows).</item>
/// <item>Sanitize with HtmlSanitizer. Elements it doesn't allow are unwrapped, so their text stays and
/// word counts don't change. Links may point anywhere (a click is the user's choice), but anything the
/// browser fetches by itself (image sources, CSS <c>url()</c>) must be an inline <c>data:</c> image or a
/// path on the app itself, so a document can never make the browser call outside the network.</item>
/// </list>
/// Cleaning is idempotent: cleaning clean HTML returns it unchanged.
/// </remarks>
public sealed partial class DocumentHtmlCleaner : IHtmlCleaner
{
    private static readonly HtmlParser s_parser = new();

    /// <summary>Removed with their content: they hold code, not text.</summary>
    private static readonly string[] s_removedWithContent =
        ["script", "style", "template", "noscript", "iframe", "frame", "frameset", "object", "embed", "applet", "head", "title", "meta", "link", "base"];

    private static readonly string[] s_formTags =
        ["form", "input", "button", "select", "option", "optgroup", "textarea", "fieldset", "legend", "label", "datalist", "output"];

    private static readonly string[] s_positioning = ["position", "top", "right", "bottom", "left", "z-index", "transform"];

    private static readonly HashSet<string> s_blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "dd", "div", "dt", "figcaption", "footer",
        "h1", "h2", "h3", "h4", "h5", "h6", "header", "li", "p", "pre", "section", "td", "th",
    };

    /// <summary><c>&lt;font size&gt;</c> 1–7 as CSS keywords, as browsers map them.</summary>
    private static readonly string[] s_fontSizes = ["x-small", "small", "medium", "large", "x-large", "xx-large", "xxx-large"];

    private readonly HtmlSanitizer _sanitizer;

    public DocumentHtmlCleaner()
    {
        _sanitizer = new HtmlSanitizer { KeepChildNodes = true };

        // HtmlSanitizer allows form controls by default; documents never need them, and a form could post somewhere.
        foreach (var tag in s_formTags)
        {
            _sanitizer.AllowedTags.Remove(tag);
        }

        // Nor positioning: a positioned element could cover the app's own controls.
        foreach (var property in s_positioning)
        {
            _sanitizer.AllowedCssProperties.Remove(property);
        }

        _sanitizer.AllowedSchemes.Add("mailto");
        _sanitizer.AllowedSchemes.Add("data");
        _sanitizer.FilterUrl += (_, e) => e.SanitizedUrl = IsAllowedUrl(e.Tag, e.SanitizedUrl) ? e.SanitizedUrl : null;
    }

    public string Clean(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        if (string.IsNullOrWhiteSpace(html))
        {
            return "";
        }

        var document = s_parser.ParseDocument(StorableText.Clean(html));
        if (document.Body is not { } body)
        {
            return "";
        }

        foreach (var element in document.QuerySelectorAll(string.Join(',', s_removedWithContent)).ToList())
        {
            element.Remove();
        }

        foreach (var font in body.QuerySelectorAll("font").ToList())
        {
            ReplaceFont(font);
        }

        foreach (var span in body.QuerySelectorAll("span").Where(s => s.Attributes.Length == 0).ToList())
        {
            Unwrap(span);
        }

        foreach (var block in body.QuerySelectorAll("*").Where(e => s_blocks.Contains(e.LocalName)).ToList())
        {
            RemoveTrailingBreak(block);
        }

        return _sanitizer.Sanitize(body.InnerHtml).Trim();
    }

    /// <summary>
    /// Links (<c>a href</c>) may use http, https or mailto, or be relative. Everything else the
    /// browser would load by itself may only be a <c>data:</c> image or a path on this app.
    /// </summary>
    private static bool IsAllowedUrl(IElement? element, string? url)
    {
        if (url is null)
        {
            return false;
        }

        var value = url.Trim();
        var isLink = element?.LocalName == "a";
        if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return !isLink && DataImage().IsMatch(value);
        }

        var isAbsolute = Uri.TryCreate(value, UriKind.Absolute, out var uri) && !value.StartsWith('/');
        if (isLink)
        {
            return !isAbsolute || uri!.Scheme is "http" or "https" or "mailto";
        }

        // A path on the app itself: not absolute, and not protocol-relative ("//host/…" or "\\host\…").
        return !isAbsolute && !value.StartsWith("//", StringComparison.Ordinal) && !value.StartsWith(@"\\", StringComparison.Ordinal)
            && !value.StartsWith(@"/\", StringComparison.Ordinal) && !value.StartsWith(@"\/", StringComparison.Ordinal);
    }

    /// <summary>Replaces <c>&lt;font face size color&gt;</c> with a span carrying the same styles.</summary>
    private static void ReplaceFont(IElement font)
    {
        var style = new StringBuilder();
        if (font.GetAttribute("face") is { Length: > 0 } face)
        {
            style.Append("font-family: ").Append(CssSafe(face)).Append("; ");
        }

        if (font.GetAttribute("size") is { Length: > 0 } size && FontSize(size) is { } cssSize)
        {
            style.Append("font-size: ").Append(cssSize).Append("; ");
        }

        if (font.GetAttribute("color") is { Length: > 0 } color)
        {
            style.Append("color: ").Append(CssSafe(color)).Append("; ");
        }

        if (font.GetAttribute("style") is { Length: > 0 } existing)
        {
            style.Append(existing);
        }

        if (style.Length == 0)
        {
            Unwrap(font);
            return;
        }

        var span = font.Owner!.CreateElement("span");
        span.SetAttribute("style", style.ToString().Trim());
        while (font.FirstChild is { } child)
        {
            span.AppendChild(child);
        }

        font.Replace(span);
    }

    /// <summary>The CSS keyword for a <c>size</c> of 1–7, or +n / -n relative to 3, as browsers read it.</summary>
    private static string? FontSize(string size)
    {
        var text = size.Trim();
        var relative = text.StartsWith('+') || text.StartsWith('-');
        if (!int.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        var level = Math.Clamp(relative ? 3 + value : value, 1, 7);
        return s_fontSizes[level - 1];
    }

    /// <summary>Drops characters that could end the declaration or the attribute; the sanitizer checks the rest.</summary>
    private static string CssSafe(string value) => CssUnsafe().Replace(value, "");

    private static void Unwrap(IElement element)
    {
        var parent = element.Parent;
        if (parent is null)
        {
            return;
        }

        while (element.FirstChild is { } child)
        {
            parent.InsertBefore(child, element);
        }

        element.Remove();
    }

    /// <summary>Removes a <c>&lt;br&gt;</c> that ends a block right after text or an inline element (never shown).</summary>
    private static void RemoveTrailingBreak(IElement block)
    {
        var last = LastMeaningfulChild(block);
        if (last is IElement { LocalName: "br" } br && PreviousMeaningfulSibling(br) is { } before && before is not IElement { LocalName: "br" })
        {
            br.Remove();
        }
    }

    private static INode? LastMeaningfulChild(INode parent)
    {
        for (var node = parent.LastChild; node is not null; node = node.PreviousSibling)
        {
            if (IsMeaningful(node))
            {
                return node;
            }
        }

        return null;
    }

    private static INode? PreviousMeaningfulSibling(INode node)
    {
        for (var sibling = node.PreviousSibling; sibling is not null; sibling = sibling.PreviousSibling)
        {
            if (IsMeaningful(sibling))
            {
                return sibling;
            }
        }

        return null;
    }

    private static bool IsMeaningful(INode node) => node switch
    {
        IText text => !string.IsNullOrWhiteSpace(text.Data),
        IElement => true,
        _ => false,
    };

    [GeneratedRegex(@"^data:image/(png|jpeg|gif|webp|bmp);base64,[A-Za-z0-9+/=\s]+$", RegexOptions.IgnoreCase)]
    private static partial Regex DataImage();

    [GeneratedRegex(@"[;{}""\\<>]")]
    private static partial Regex CssUnsafe();
}
