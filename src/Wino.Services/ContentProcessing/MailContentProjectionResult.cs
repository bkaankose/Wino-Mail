#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public sealed class MailContentProjectionResult
{
    private static readonly Regex Marker = new Regex("⟦(?<close>/)?(?<id>[ip]\\d+)⟧", RegexOptions.Compiled);

    private readonly HtmlDocument _document;

    private readonly IReadOnlyList<MailContentSegmentBinding> _bindings;

    public MailContentProjection Projection { get; }

    internal MailContentProjectionResult(HtmlDocument document, MailContentProjection projection, IReadOnlyList<MailContentSegmentBinding> bindings)
    {
        _document = document;
        Projection = projection;
        _bindings = bindings;
    }

    public string ApplyTranslations(IReadOnlyDictionary<string, string> translations)
    {
        ValidateTranslations(translations);
        foreach (MailContentSegmentBinding binding in _bindings)
        {
            // A segment that comes back unchanged keeps its original markup byte for byte.
            if (translations.TryGetValue(binding.Segment.Id, out string? value) &&
                !string.Equals(value, binding.Segment.Text, StringComparison.Ordinal))
            {
                binding.Node.InnerHtml = RenderTemplate(binding, value, readerMode: false);
            }
        }
        return _document.DocumentNode.InnerHtml.Trim();
    }

    public string RenderReaderHtml(IReadOnlyDictionary<string, string>? translations = null, string signatureLabel = "Signature", string quotedHistoryLabel = "Quoted history")
    {
        if (translations != null)
        {
            ValidateTranslations(translations);
        }
        StringBuilder stringBuilder = new StringBuilder("<article class=\"wino-reader\">");
        AppendSection(stringBuilder, MailContentSection.CurrentMessage, translations);
        AppendCollapsibleSection(stringBuilder, MailContentSection.Signature, signatureLabel, translations);
        AppendCollapsibleSection(stringBuilder, MailContentSection.QuotedHistory, quotedHistoryLabel, translations);
        stringBuilder.Append("</article>");
        return stringBuilder.ToString();
    }

    public void ValidateTranslations(IReadOnlyDictionary<string, string> translations)
    {
        ArgumentNullException.ThrowIfNull(translations, "translations");
        HashSet<string> expectedIds = Projection.Segments.Select((MailContentSegment x) => x.Id).ToHashSet<string>(StringComparer.Ordinal);
        if (!expectedIds.SetEquals(translations.Keys))
        {
            throw new InvalidOperationException("Translation output does not contain the exact source segment id set.");
        }
        foreach (MailContentSegmentBinding item in _bindings.Where((MailContentSegmentBinding x) => expectedIds.Contains(x.Segment.Id)))
        {
            string text = translations[item.Segment.Id];
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new InvalidOperationException("Translation '" + item.Segment.Id + "' is empty.");
            }
            ValidateMarkers(item, text);
        }
    }

    private void AppendSection(StringBuilder builder, MailContentSection section, IReadOnlyDictionary<string, string>? translations)
    {
        foreach (MailContentSegmentBinding item in _bindings.Where((MailContentSegmentBinding x) => x.Segment.Section == section))
        {
            string? value;
            string template = ((translations != null && translations.TryGetValue(item.Segment.Id, out value)) ? value! : item.Segment.Text);
            string value2 = ReaderTag(item.Segment.Kind);
            builder.Append('<').Append(value2).Append('>')
                .Append(RenderTemplate(item, template, readerMode: true))
                .Append("</")
                .Append(value2)
                .Append('>');
        }
    }

    private void AppendCollapsibleSection(StringBuilder builder, MailContentSection section, string label, IReadOnlyDictionary<string, string>? translations)
    {
        if (_bindings.Any((MailContentSegmentBinding x) => x.Segment.Section == section))
        {
            builder.Append("<details><summary>").Append(HtmlText.Encode(label)).Append("</summary>");
            AppendSection(builder, section, translations);
            builder.Append("</details>");
        }
    }

    private static string ReaderTag(MailContentSegmentKind kind)
    {
        return kind switch
        {
            MailContentSegmentKind.Heading => "h2", 
            MailContentSegmentKind.ListItem => "p", 
            MailContentSegmentKind.Quote => "blockquote", 
            MailContentSegmentKind.Code => "pre", 
            _ => "p", 
        };
    }

    private static string RenderTemplate(MailContentSegmentBinding binding, string template, bool readerMode)
    {
        ValidateMarkers(binding, template);
        StringBuilder stringBuilder = new StringBuilder();
        int num = 0;
        foreach (Match item in Marker.Matches(template))
        {
            int num2 = num;
            AppendEncodedText(stringBuilder, template.Substring(num2, item.Index - num2));
            string value = item.Groups["id"].Value;
            bool success = item.Groups["close"].Success;
            InlineBinding inlineBinding = binding.InlineBindings[value];
            if (inlineBinding.IsLiteral)
            {
                AppendEncodedText(stringBuilder, inlineBinding.Literal!);
            }
            else if (readerMode)
            {
                if (MailContentProjector.SafeReaderInlineElements.Contains(inlineBinding.Node!.Name))
                {
                    stringBuilder.Append(success ? ("</" + inlineBinding.Node.Name + ">") : BuildReaderOpeningTag(inlineBinding.Node));
                }
            }
            else
            {
                stringBuilder.Append(success ? inlineBinding.ClosingTag : inlineBinding.OpeningTag);
            }
            num = item.Index + item.Length;
        }
        AppendEncodedText(stringBuilder, template.Substring(num));
        return stringBuilder.ToString();
    }

    private static string BuildReaderOpeningTag(HtmlNode node)
    {
        if (node.Name != "a")
        {
            return "<" + node.Name + ">";
        }
        Uri? result;
        bool flag = Uri.TryCreate(node.GetAttributeValue("href", string.Empty), UriKind.Absolute, out result);
        if (flag)
        {
            bool flag2;
            switch (result!.Scheme)
            {
            case "http":
            case "https":
            case "mailto":
                flag2 = true;
                break;
            default:
                flag2 = false;
                break;
            }
            flag = flag2;
        }
        if (!flag)
        {
            return "<a>";
        }
        return "<a href=\"" + HtmlText.EncodeAttribute(result!.ToString()) + "\">";
    }

    private static void AppendEncodedText(StringBuilder builder, string text)
    {
        builder.Append(HtmlText.Encode(text).Replace("\n", "<br>", StringComparison.Ordinal));
    }

    private static void ValidateMarkers(MailContentSegmentBinding binding, string translated)
    {
        string[] array = (from x in Marker.Matches(binding.Segment.Text)
            select x.Value).Order<string>(StringComparer.Ordinal).ToArray();
        if (!MemoryExtensions.SequenceEqual(other: (ReadOnlySpan<string>)(from x in Marker.Matches(translated)
            select x.Value).Order<string>(StringComparer.Ordinal).ToArray(), span: (ReadOnlySpan<string>)array, comparer: (IEqualityComparer<string>?)StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Translation '" + binding.Segment.Id + "' changed protected markers.");
        }
        Stack<string> stack = new Stack<string>();
        foreach (Match item in Marker.Matches(translated))
        {
            string value = item.Groups["id"].Value;
            if (!binding.InlineBindings.TryGetValue(value, out InlineBinding? value2))
            {
                throw new InvalidOperationException("Translation '" + binding.Segment.Id + "' introduced an unknown marker.");
            }
            if (!value2.IsLiteral)
            {
                if (!item.Groups["close"].Success)
                {
                    stack.Push(value);
                }
                else if (stack.Count == 0 || stack.Pop() != value)
                {
                    throw new InvalidOperationException("Translation '" + binding.Segment.Id + "' contains unbalanced inline markers.");
                }
            }
        }
        if (stack.Count != 0)
        {
            throw new InvalidOperationException("Translation '" + binding.Segment.Id + "' contains unbalanced inline markers.");
        }
    }
}
