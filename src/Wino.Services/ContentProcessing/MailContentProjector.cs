#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public sealed partial class MailContentProjector : IMailContentProjector
{
    private sealed class ProjectionState
    {
        public int SegmentIndex { get; set; }

        public int InlineIndex { get; set; }

        public int ProtectedIndex { get; set; }
    }

    public const string ProjectionVersion = "mail-content-v2";

    private static readonly HashSet<string> DroppedElements = new HashSet<string>
    {
        "applet", "audio", "button", "canvas", "embed", "form", "frame", "frameset", "head", "iframe",
        "img", "input", "link", "map", "meta", "noscript", "object", "option", "picture", "script",
        "select", "source", "style", "svg", "template", "textarea", "track", "video"
    };

    private static readonly HashSet<string> BlockElements = new HashSet<string>
    {
        "address", "article", "aside", "blockquote", "dd", "div", "dl", "dt", "figcaption", "figure",
        "footer", "h1", "h2", "h3", "h4", "h5", "h6", "header", "li", "main",
        "nav", "p", "pre", "section", "td", "th"
    };

    private static readonly HashSet<string> ProtectedInlineElements = new HashSet<string>
    {
        "a", "b", "code", "em", "i", "kbd", "mark", "s", "small", "span",
        "strong", "sub", "sup", "u"
    };

    internal static readonly HashSet<string> SafeReaderInlineElements = new HashSet<string>
    {
        "a", "b", "code", "em", "i", "kbd", "mark", "s", "small", "strong",
        "sub", "sup", "u"
    };

    private static readonly string[] QuotedContainerMarkers = new string[9] { "gmail_quote", "gmail_extra", "yahoo_quoted", "protonmail_quote", "moz-cite-prefix", "moz-forward-container", "outlookmessageheader", "replyForwardMsg", "skype_c2c_menu_container" };

    public MailContentProjectionResult Project(string html, MailContentProjectionProfile profile, int maxInputCharacters = 1000000)
    {
        ArgumentNullException.ThrowIfNull(html, "html");
        if (html.Length > maxInputCharacters)
        {
            throw new ArgumentOutOfRangeException("html", "HTML input exceeds the configured limit.");
        }
        HtmlDocument htmlDocument = new HtmlDocument
        {
            OptionFixNestedTags = true,
            OptionAutoCloseOnEnd = true
        };
        htmlDocument.LoadHtml(html);
        if (profile != MailContentProjectionProfile.Translation)
        {
            RemoveDroppedAndHiddenNodes(htmlDocument.DocumentNode);
        }
        List<MailContentSegmentBinding> list = new List<MailContentSegmentBinding>();
        ProjectionState state = new ProjectionState();
        CollectSegments(htmlDocument.DocumentNode, MailContentSection.CurrentMessage, list, state);
        MailContentSegment[] array = (from binding in list
            where IncludesSection(profile, binding.Segment.Section)
            select binding.Segment).ToArray();
        string text = MailTextNormalizer.Normalize(string.Join(Environment.NewLine, array.Select((MailContentSegment x) => StripMarkers(x.Text))));
        if (profile == MailContentProjectionProfile.Preview && text.Length > 500)
        {
            text = text.Substring(0, 500).TrimEnd();
        }
        string contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{"mail-content-v2"}\n{profile}\n{text}"))).ToLowerInvariant();
        MailContentProjection projection = new MailContentProjection("mail-content-v2", profile, array, text, contentHash);
        return new MailContentProjectionResult(htmlDocument, projection, list);
    }

    private static bool IncludesSection(MailContentProjectionProfile profile, MailContentSection section)
    {
        if (((uint)profile > 1u && profile != MailContentProjectionProfile.Accessibility) || 1 == 0)
        {
            return section == MailContentSection.CurrentMessage;
        }
        return true;
    }

    private static void RemoveDroppedAndHiddenNodes(HtmlNode node)
    {
        HtmlNode[] array = node.ChildNodes.ToArray();
        foreach (HtmlNode htmlNode in array)
        {
            if (htmlNode.NodeType == HtmlNodeType.Comment || (htmlNode.NodeType == HtmlNodeType.Element && (DroppedElements.Contains(htmlNode.Name) || IsHidden(htmlNode))))
            {
                htmlNode.Remove();
            }
            else
            {
                RemoveDroppedAndHiddenNodes(htmlNode);
            }
        }
    }

    private static void CollectSegments(HtmlNode node, MailContentSection inheritedSection, List<MailContentSegmentBinding> bindings, ProjectionState state)
    {
        HtmlNodeType nodeType = node.NodeType;
        bool flag = (uint)nodeType <= 1u;
        if (!flag || (node.NodeType == HtmlNodeType.Element && (DroppedElements.Contains(node.Name) || IsHidden(node))))
        {
            return;
        }
        MailContentSection mailContentSection = ResolveSection(node, inheritedSection);
        if (node.NodeType == HtmlNodeType.Element && IsLeafSemanticBlock(node))
        {
            MailContentSegmentBinding? mailContentSegmentBinding = CreateBinding(node, mailContentSection, state);
            if (mailContentSegmentBinding is not null)
            {
                bindings.Add(mailContentSegmentBinding);
            }
            return;
        }
        List<HtmlNode> list = new List<HtmlNode>();
        HtmlNode[] array = node.ChildNodes.ToArray();
        foreach (HtmlNode htmlNode in array)
        {
            if (htmlNode.NodeType == HtmlNodeType.Element && (DroppedElements.Contains(htmlNode.Name) || IsHidden(htmlNode)))
            {
                FlushInlineRun(node, list, mailContentSection, bindings, state);
            }
            else if (ContainsSemanticBlock(htmlNode))
            {
                FlushInlineRun(node, list, mailContentSection, bindings, state);
                CollectSegments(htmlNode, mailContentSection, bindings, state);
            }
            else
            {
                list.Add(htmlNode);
            }
        }
        FlushInlineRun(node, list, mailContentSection, bindings, state);
        if (node.NodeType == HtmlNodeType.Document && bindings.Count == 0)
        {
            MailContentSegmentBinding? mailContentSegmentBinding2 = CreateBinding(node, mailContentSection, state);
            if (mailContentSegmentBinding2 is not null)
            {
                bindings.Add(mailContentSegmentBinding2);
            }
        }
    }

    private static bool ContainsSemanticBlock(HtmlNode node)
    {
        if (node.NodeType == HtmlNodeType.Element)
        {
            if (!BlockElements.Contains(node.Name))
            {
                return node.Descendants().Any((HtmlNode descendant) => BlockElements.Contains(descendant.Name));
            }
            return true;
        }
        return false;
    }

    private static void FlushInlineRun(HtmlNode parent, List<HtmlNode> nodes, MailContentSection section, List<MailContentSegmentBinding> bindings, ProjectionState state)
    {
        if (nodes.Count == 0)
        {
            return;
        }
        if (nodes.All((HtmlNode node) => string.IsNullOrWhiteSpace(HtmlEntity.DeEntitize(node.InnerText))))
        {
            nodes.Clear();
            return;
        }
        HtmlNode refChild = nodes[0];
        HtmlNode htmlNode = parent.OwnerDocument.CreateElement("span");
        parent.InsertBefore(htmlNode, refChild);
        foreach (HtmlNode node in nodes)
        {
            node.Remove();
            htmlNode.AppendChild(node);
        }
        nodes.Clear();
        MailContentSegmentBinding? mailContentSegmentBinding = CreateBinding(htmlNode, section, state);
        if (mailContentSegmentBinding is not null)
        {
            bindings.Add(mailContentSegmentBinding);
        }
        else
        {
            htmlNode.Remove();
        }
    }

    private static bool IsLeafSemanticBlock(HtmlNode node)
    {
        if (!BlockElements.Contains(node.Name))
        {
            return false;
        }
        return !node.Descendants().Any((HtmlNode descendant) => descendant != node && BlockElements.Contains(descendant.Name));
    }

    private static MailContentSegmentBinding? CreateBinding(HtmlNode node, MailContentSection section, ProjectionState state)
    {
        Dictionary<string, InlineBinding> dictionary = new Dictionary<string, InlineBinding>(StringComparer.Ordinal);
        string template = BuildTemplate(node, dictionary, state);
        template = ProtectLiterals(template, dictionary, state);
        template = NormalizeTemplate(template);
        if (string.IsNullOrWhiteSpace(StripMarkers(template)))
        {
            return null;
        }
        if (section == MailContentSection.CurrentMessage && SignatureDelimiter().IsMatch(StripMarkers(template)))
        {
            section = MailContentSection.Signature;
        }
        return new MailContentSegmentBinding(new MailContentSegment($"s{++state.SegmentIndex:000000}", section, ResolveKind(node, section), template), node, dictionary);
    }

    private static string BuildTemplate(HtmlNode root, Dictionary<string, InlineBinding> bindings, ProjectionState state)
    {
        StringBuilder stringBuilder = new StringBuilder();
        foreach (HtmlNode childNode in root.ChildNodes)
        {
            AppendTemplateNode(childNode, stringBuilder, bindings, state);
        }
        return stringBuilder.ToString();
    }

    private static void AppendTemplateNode(HtmlNode node, StringBuilder builder, Dictionary<string, InlineBinding> bindings, ProjectionState state)
    {
        if (node.NodeType == HtmlNodeType.Text)
        {
            builder.Append(HtmlEntity.DeEntitize(node.InnerText));
        }
        else
        {
            if (node.NodeType != HtmlNodeType.Element)
            {
                return;
            }
            if (node.Name == "br")
            {
                builder.AppendLine();
                return;
            }
            if (!ProtectedInlineElements.Contains(node.Name))
            {
                foreach (HtmlNode childNode in node.ChildNodes)
                {
                    AppendTemplateNode(childNode, builder, bindings, state);
                }
                return;
            }
            string text = $"i{++state.InlineIndex}";
            bindings[text] = InlineBinding.ForElement(node);
            builder.Append('⟦').Append(text).Append('⟧');
            foreach (HtmlNode childNode2 in node.ChildNodes)
            {
                AppendTemplateNode(childNode2, builder, bindings, state);
            }
            builder.Append("⟦/").Append(text).Append('⟧');
        }
    }

    private static string ProtectLiterals(string template, Dictionary<string, InlineBinding> bindings, ProjectionState state)
    {
        return ProtectedLiteral().Replace(template, delegate(Match match)
        {
            string text = $"p{++state.ProtectedIndex}";
            bindings[text] = InlineBinding.ForLiteral(match.Value);
            return "⟦" + text + "⟧";
        });
    }

    private static string NormalizeTemplate(string value)
    {
        string input = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        input = HorizontalWhitespace().Replace(input, " ");
        input = ExcessLineBreaks().Replace(input, "\n\n");
        return input.Trim();
    }

    internal static string StripMarkers(string value)
    {
        return MailTextNormalizer.Normalize(AnyMarker().Replace(value ?? string.Empty, string.Empty));
    }

    private static MailContentSection ResolveSection(HtmlNode node, MailContentSection inherited)
    {
        if (inherited != MailContentSection.CurrentMessage)
        {
            return inherited;
        }
        if (node.Name.Equals("blockquote", StringComparison.OrdinalIgnoreCase) || HasMarker(node, QuotedContainerMarkers))
        {
            return MailContentSection.QuotedHistory;
        }
        if (!HasMarker(node, ["signature", "mail-signature", "gmail_signature", "protonmail_signature"]))
        {
            return inherited;
        }
        return MailContentSection.Signature;
    }

    private static bool HasMarker(HtmlNode node, IReadOnlyList<string> markers)
    {
        string marker = node.GetAttributeValue("id", string.Empty) + " " + node.GetAttributeValue("class", string.Empty);
        return markers.Any((string value) => marker.Contains(value, StringComparison.OrdinalIgnoreCase));
    }

    private static MailContentSegmentKind ResolveKind(HtmlNode node, MailContentSection section)
    {
        switch (section)
        {
        case MailContentSection.Signature:
            return MailContentSegmentKind.Signature;
        case MailContentSection.QuotedHistory:
            return MailContentSegmentKind.Quote;
        default:
            switch (node.Name.ToLowerInvariant())
            {
            case "h1":
            case "h2":
            case "h3":
            case "h4":
            case "h5":
            case "h6":
                return MailContentSegmentKind.Heading;
            case "li":
                return MailContentSegmentKind.ListItem;
            case "blockquote":
                return MailContentSegmentKind.Quote;
            case "td":
            case "th":
                return MailContentSegmentKind.TableCell;
            case "pre":
            case "code":
                return MailContentSegmentKind.Code;
            default:
                return MailContentSegmentKind.Paragraph;
            }
        }
    }

    private static bool IsHidden(HtmlNode node)
    {
        if (node.Attributes["hidden"] != null || node.GetAttributeValue("aria-hidden", string.Empty).Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (HiddenStyle().IsMatch(node.GetAttributeValue("style", string.Empty)))
        {
            return true;
        }
        string input = node.GetAttributeValue("id", string.Empty) + " " + node.GetAttributeValue("class", string.Empty);
        return HiddenMarker().IsMatch(input);
    }

    [GeneratedRegex("(?:display\\s*:\\s*none|visibility\\s*:\\s*hidden|opacity\\s*:\\s*0(?:[;\\s]|$))", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenStyle();

    [GeneratedRegex("(?:^|[\\s_-])(?:hidden|preheader|preview|tracking|tracker|pixel)(?:$|[\\s_-])", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenMarker();

    [GeneratedRegex("(?:\\{\\{[^{}\\r\\n]+\\}\\}|%[A-Za-z][A-Za-z0-9_.-]*%|(?:https?://|mailto:)[^\\s<>⟦⟧]+|[A-Z0-9._%+-]+@[A-Z0-9.-]+\\.[A-Z]{2,})", RegexOptions.IgnoreCase)]
    private static partial Regex ProtectedLiteral();

    [GeneratedRegex("⟦/?[ip]\\d+⟧")]
    private static partial Regex AnyMarker();

    [GeneratedRegex("[\\t\\f\\v ]+")]
    private static partial Regex HorizontalWhitespace();

    [GeneratedRegex("\\n{3,}")]
    private static partial Regex ExcessLineBreaks();

    [GeneratedRegex("^\\s*--\\s*(?:\\n|$)")]
    private static partial Regex SignatureDelimiter();
}
