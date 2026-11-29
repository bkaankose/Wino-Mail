#nullable enable
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace Wino.Core.Domain.Models.AutomaticReplies;

/// <summary>
/// Converts automatic reply messages between the server's HTML and the plain text the editor shows. Paragraphs and
/// line breaks survive both ways; any other formatting is reported so the editor can warn that saving drops it.
/// </summary>
public static class AutomaticReplyMessageText
{
    private static readonly HashSet<string> SkippedContentTags = new(StringComparer.OrdinalIgnoreCase) { "head", "style", "script", "title" };

    private static readonly HashSet<string> LineBlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "div", "li", "tr", "ul", "ol", "table", "blockquote", "pre", "h1", "h2", "h3", "h4", "h5", "h6"
    };

    private static readonly HashSet<string> FormattingTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "b", "strong", "i", "em", "u", "s", "strike", "a", "img", "table", "font", "ul", "ol", "li",
        "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "code", "sup", "sub", "hr"
    };

    public static string ToPlainText(string? html, out bool hadFormatting)
    {
        hadFormatting = false;

        if (string.IsNullOrWhiteSpace(html))
            return string.Empty;

        if (html.IndexOf('<') < 0)
            return NormalizeLineEndings(html).Trim();

        var builder = new StringBuilder(html.Length);
        var index = 0;

        while (index < html.Length)
        {
            var tagStart = html.IndexOf('<', index);
            if (tagStart < 0)
            {
                AppendText(builder, html.AsSpan(index));
                break;
            }

            AppendText(builder, html.AsSpan(index, tagStart - index));

            if (string.CompareOrdinal(html, tagStart, "<!--", 0, 4) == 0)
            {
                var commentEnd = html.IndexOf("-->", tagStart + 4, StringComparison.Ordinal);
                index = commentEnd < 0 ? html.Length : commentEnd + 3;
                continue;
            }

            var tagEnd = html.IndexOf('>', tagStart + 1);
            if (tagEnd < 0)
                break;

            var (name, isClosing) = ReadTagName(html, tagStart + 1, tagEnd);
            index = tagEnd + 1;

            if (name.Length == 0)
                continue;

            if (!isClosing && SkippedContentTags.Contains(name))
            {
                var closing = html.IndexOf("</" + name, index, StringComparison.OrdinalIgnoreCase);
                if (closing < 0)
                    break;

                var closingEnd = html.IndexOf('>', closing);
                index = closingEnd < 0 ? html.Length : closingEnd + 1;
                continue;
            }

            if (FormattingTags.Contains(name))
                hadFormatting = true;

            if (name.Equals("br", StringComparison.OrdinalIgnoreCase))
                builder.Append('\n');
            else if (name.Equals("p", StringComparison.OrdinalIgnoreCase))
                EnsureLineBreaks(builder, 2);
            else if (LineBlockTags.Contains(name))
                EnsureLineBreaks(builder, 1);
        }

        return TrimLines(builder.ToString());
    }

    /// <summary>One paragraph per block separated by a blank line, a line break for each single newline.</summary>
    public static string ToHtml(string? plainText)
    {
        var text = NormalizeLineEndings(plainText ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;

        var builder = new StringBuilder("<html><body>");

        foreach (var paragraph in SplitParagraphs(text))
        {
            builder.Append("<p>");
            var lines = paragraph.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                    builder.Append("<br>");

                builder.Append(WebUtility.HtmlEncode(lines[i]));
            }

            builder.Append("</p>");
        }

        builder.Append("</body></html>");
        return builder.ToString();
    }

    private static IEnumerable<string> SplitParagraphs(string text)
    {
        var current = new StringBuilder();

        foreach (var line in text.Split('\n'))
        {
            if (line.Trim().Length == 0)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                continue;
            }

            if (current.Length > 0)
                current.Append('\n');

            current.Append(line.TrimEnd());
        }

        if (current.Length > 0)
            yield return current.ToString();
    }

    private static (string Name, bool IsClosing) ReadTagName(string html, int start, int end)
    {
        var position = start;
        while (position < end && char.IsWhiteSpace(html[position]))
            position++;

        var isClosing = position < end && html[position] == '/';
        if (isClosing)
            position++;

        var nameStart = position;
        while (position < end && char.IsLetterOrDigit(html[position]))
            position++;

        return (html[nameStart..position], isClosing);
    }

    private static void AppendText(StringBuilder builder, ReadOnlySpan<char> raw)
    {
        if (raw.IsEmpty)
            return;

        var collapsed = new StringBuilder(raw.Length);
        var previousWasSpace = builder.Length == 0 || builder[^1] is ' ' or '\n';

        foreach (var character in raw)
        {
            if (char.IsWhiteSpace(character))
            {
                if (!previousWasSpace)
                    collapsed.Append(' ');

                previousWasSpace = true;
                continue;
            }

            collapsed.Append(character);
            previousWasSpace = false;
        }

        builder.Append(WebUtility.HtmlDecode(collapsed.ToString()).Replace(' ', ' '));
    }

    private static void EnsureLineBreaks(StringBuilder builder, int count)
    {
        if (builder.Length == 0)
            return;

        var existing = 0;
        for (var i = builder.Length - 1; i >= 0 && builder[i] == '\n'; i--)
            existing++;

        for (var i = existing; i < count; i++)
            builder.Append('\n');
    }

    private static string TrimLines(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            lines[i] = lines[i].Trim(' ');

        return string.Join('\n', lines).Trim('\n', ' ');
    }

    private static string NormalizeLineEndings(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n');
}
