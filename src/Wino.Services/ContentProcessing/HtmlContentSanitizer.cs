#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public sealed partial class HtmlContentSanitizer : IHtmlContentSanitizer
{
    private readonly MailContentProjector _projector = new MailContentProjector();

    private static readonly HashSet<string> BreakTags = new HashSet<string>
    {
        "address", "article", "aside", "blockquote", "br", "dd", "div", "dl", "dt", "figcaption",
        "figure", "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "hr",
        "li", "main", "nav", "ol", "p", "pre", "section", "table", "tbody", "td",
        "tfoot", "th", "thead", "tr", "ul"
    };

    private static readonly HashSet<string> DropWithContents = new HashSet<string>
    {
        "applet", "audio", "button", "canvas", "embed", "form", "frame", "frameset", "head", "iframe",
        "img", "input", "link", "map", "meta", "noscript", "object", "option", "picture", "script",
        "select", "source", "style", "svg", "template", "textarea", "track", "video"
    };

    private static readonly string[] QuotedContainerMarkers = new string[9] { "gmail_quote", "gmail_extra", "yahoo_quoted", "protonmail_quote", "moz-cite-prefix", "moz-forward-container", "outlookmessageheader", "replyForwardMsg", "skype_c2c_menu_container" };

    public SanitizedMailBody Sanitize(string html, int maxInputCharacters)
    {
        ArgumentNullException.ThrowIfNull(html, "html");
        MailContentProjectionResult mailContentProjectionResult = _projector.Project(html, MailContentProjectionProfile.Reader, maxInputCharacters);
        return new SanitizedMailBody(DequotedText: _projector.Project(html, MailContentProjectionProfile.Inference, maxInputCharacters).Projection.NormalizedText, SecurityCleanText: mailContentProjectionResult.Projection.NormalizedText);
    }

    private static string ExtractVisibleText(HtmlNode root, bool removeQuotedContainers)
    {
        StringBuilder stringBuilder = new StringBuilder();
        Append(root, stringBuilder, removeQuotedContainers);
        return MailTextNormalizer.Normalize(stringBuilder.ToString());
    }

    private static void Append(HtmlNode node, StringBuilder builder, bool removeQuotedContainers)
    {
        if (node.NodeType == HtmlNodeType.Comment)
        {
            return;
        }
        if (node.NodeType == HtmlNodeType.Text)
        {
            builder.Append(HtmlEntity.DeEntitize(node.InnerText));
            return;
        }
        HtmlNodeType nodeType = node.NodeType;
        if ((uint)nodeType > 1u)
        {
            return;
        }
        string item = node.Name.ToLowerInvariant();
        if (DropWithContents.Contains(item) || IsHidden(node) || (removeQuotedContainers && IsQuotedContainer(node)))
        {
            return;
        }
        bool flag = BreakTags.Contains(item);
        if (flag && builder.Length > 0)
        {
            builder.AppendLine();
        }
        foreach (HtmlNode childNode in node.ChildNodes)
        {
            Append(childNode, builder, removeQuotedContainers);
        }
        if (flag)
        {
            builder.AppendLine();
        }
    }

    private static bool IsQuotedContainer(HtmlNode node)
    {
        if (node.Name.Equals("blockquote", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        string marker = node.GetAttributeValue("id", string.Empty) + " " + node.GetAttributeValue("class", string.Empty);
        return QuotedContainerMarkers.Any((string value) => marker.Contains(value, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsHidden(HtmlNode node)
    {
        if (node.Attributes["hidden"] != null || node.GetAttributeValue("aria-hidden", string.Empty).Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        string attributeValue = node.GetAttributeValue("style", string.Empty);
        if (HiddenStyle().IsMatch(attributeValue))
        {
            return true;
        }
        string input = node.GetAttributeValue("id", string.Empty) + " " + node.GetAttributeValue("class", string.Empty);
        return HiddenMarker().IsMatch(input);
    }

    [GeneratedRegex("(?:display\\s*:\\s*none|visibility\\s*:\\s*hidden|opacity\\s*:\\s*0(?:[;\\s]|$)|font-size\\s*:\\s*0(?:px|pt|em|rem|%|[;\\s]))", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenStyle();

    [GeneratedRegex("(?:^|[\\s_-])(?:hidden|preheader|preview|tracking|tracker|pixel)(?:$|[\\s_-])", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenMarker();
}
