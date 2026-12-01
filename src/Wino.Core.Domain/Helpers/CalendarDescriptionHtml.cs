#nullable enable
using System;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Wino.Core.Domain.Helpers;

/// <summary>
/// Event descriptions are stored as the provider sent them: HTML (Outlook, X-ALT-DESC) or plain text
/// (ICS DESCRIPTION, Gmail, CalDAV). Plain text is turned into HTML before it reaches a reader.
/// </summary>
public static partial class CalendarDescriptionHtml
{
    // Plain text often holds angle brackets (Outlook writes links as "text<https://...>"), so only
    // known HTML elements, comments and doctypes mark a description as HTML.
    [GeneratedRegex(@"<!--|<!doctype\s|</?(?:html|head|body|meta|style|title|div|span|p|br|hr|a|b|i|u|s|em|strong|font|small|big|sub|sup|center|blockquote|pre|code|ul|ol|li|dl|dt|dd|table|thead|tbody|tfoot|tr|td|th|caption|col|colgroup|img|h[1-6]|section|article|header|footer|label|del|ins|strike|tt|wbr|nobr|o:p)(?=[\s/>])[^<>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HtmlElementRegex();

    [GeneratedRegex(@"<(?<url>(?:https?://|mailto:|tel:)[^\s<>]+)>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BracketedUrlRegex();

    [GeneratedRegex(@"\b(?:https?://|mailto:)[^\s<>""]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BareUrlRegex();

    public static bool IsHtml(string? description)
        => !string.IsNullOrEmpty(description) && HtmlElementRegex().IsMatch(description);

    /// <summary>The description as HTML: HTML unchanged, plain text encoded with its line breaks and links.</summary>
    public static string ToHtml(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return string.Empty;

        return IsHtml(description) ? description : FromPlainText(description);
    }

    public static string FromPlainText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var lines = text.Trim().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var html = new StringBuilder(text.Length * 2);

        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                html.Append("<br>");

            AppendLine(html, lines[i]);
        }

        return html.ToString();
    }

    private static void AppendLine(StringBuilder html, string line)
    {
        var position = 0;

        foreach (Match match in BracketedUrlRegex().Matches(line))
        {
            var url = match.Groups["url"].Value;
            var preceding = line[position..match.Index];

            // Outlook's plain text puts the link right after its text: "Join the meeting<https://...>".
            if (preceding.Length > 0 && !char.IsWhiteSpace(preceding[^1]))
            {
                var labelStart = preceding.Length - preceding.TrimStart().Length;
                AppendText(html, preceding[..labelStart]);
                AppendLink(html, url, preceding[labelStart..]);
            }
            else
            {
                AppendText(html, preceding);
                AppendLink(html, url, url);
            }

            position = match.Index + match.Length;
        }

        AppendText(html, line[position..]);
    }

    private static void AppendText(StringBuilder html, string text)
    {
        var position = 0;

        foreach (Match match in BareUrlRegex().Matches(text))
        {
            var url = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '\'');
            if (url.Length == 0)
                continue;

            html.Append(WebUtility.HtmlEncode(text[position..match.Index]));
            AppendLink(html, url, url);
            position = match.Index + url.Length;
        }

        html.Append(WebUtility.HtmlEncode(text[position..]));
    }

    private static void AppendLink(StringBuilder html, string url, string label)
        => html.Append("<a href=\"").Append(WebUtility.HtmlEncode(url)).Append("\">").Append(WebUtility.HtmlEncode(label)).Append("</a>");
}
