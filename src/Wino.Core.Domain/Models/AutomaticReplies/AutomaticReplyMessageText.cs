#nullable enable
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace Wino.Core.Domain.Models.AutomaticReplies;

/// <summary>
/// The server's HTML for the plain text the automatic reply editor shows: one paragraph per block separated by a
/// blank line, a line break for each single newline. The view model reads the server's HTML back through
/// <c>MailHtmlText</c> in Wino.Services.
/// </summary>
public static class AutomaticReplyMessageText
{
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

    private static string NormalizeLineEndings(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n');
}
