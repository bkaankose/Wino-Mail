#nullable enable
using System;
using System.Collections.Frozen;
using Wino.Tuval.Dom;
using Wino.Tuval.Extraction;
using Wino.Tuval.Html;
using Wino.Tuval.Primitives;
using Wino.Tuval.Unicode;

namespace Wino.Services.Extensions;

/// <summary>Text from HTML strings (notes, signatures, templates, server messages) through the renderer's content layer.</summary>
public static class MailHtmlText
{
    private static readonly MailTextTools TextTools = new();

    private static readonly FrozenSet<string> FormattingTags = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "b", "strong", "i", "em", "u", "s", "strike", "a", "img", "table", "font", "ul", "ol", "li",
        "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "code", "sup", "sub", "hr");

    /// <summary>Lines per block with blank lines around paragraphs, list markers and link addresses kept.</summary>
    public static string ToPlainText(string? html)
        => string.IsNullOrWhiteSpace(html) ? string.Empty : TextTools.HtmlToPlainText(html);

    /// <summary>The visible text on one line, as the mail list previews it.</summary>
    public static string ToPreviewText(string? html, int maxLength = 0)
        => string.IsNullOrWhiteSpace(html) ? string.Empty : TextTools.GetPreviewText(HtmlMailContent.FromHtml(html), maxLength);

    /// <summary>The visible text with a line per block.</summary>
    public static string ToReadableText(string? html)
        => string.IsNullOrWhiteSpace(html) ? string.Empty : TextTools.GetReadableText(HtmlMailContent.FromHtml(html));

    /// <summary>Whether the first letter of the visible text is a right-to-left one, such as Hebrew or Arabic.</summary>
    public static bool StartsRightToLeft(string? html)
        => Bidi.FirstStrongDirection(ToPreviewText(html)) == StrongDirection.Rtl;

    /// <summary>Whether the HTML uses formatting that plain text cannot keep: emphasis, links, images, lists, tables or headings.</summary>
    public static bool HasFormatting(string? html)
    {
        if (string.IsNullOrWhiteSpace(html) || !html.Contains('<'))
            return false;

        var document = HtmlParser.ParseDocument(html);
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (FormattingTags.Contains(document.Atoms.GetString(element.LocalName)))
                return true;
        }

        return false;
    }
}
