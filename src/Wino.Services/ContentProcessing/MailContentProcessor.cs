#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Wino.Mail.Contracts.Content;

namespace Wino.Services.ContentProcessing;

public sealed partial class MailContentProcessor : IMailContentProcessor
{
    private readonly IHtmlContentSanitizer _htmlSanitizer;

    private readonly MailContentProcessingOptions _options;

    public MailContentProcessor(IHtmlContentSanitizer htmlSanitizer, MailContentProcessingOptions? options = null)
    {
        _htmlSanitizer = htmlSanitizer;
        _options = options ?? new MailContentProcessingOptions();
    }

    public PreparedMailContent Prepare(IReadOnlyList<MailAddress> from, string subject, MailBodyContent body, MailContentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(from, "from");
        ArgumentNullException.ThrowIfNull(body, "body");
        ArgumentNullException.ThrowIfNull(profile, "profile");
        profile.Validate();
        string text = string.Join(", ", from text6 in @from.Select(FormatAddress)
            where text6.Length > 0
            select text6);
        string text2 = MailTextNormalizer.NormalizeHeader(subject);
        string value = RemoveQuotedReplyAndFooter(((body.Format == MailBodyFormat.Html) ? _htmlSanitizer.Sanitize(body.Content ?? string.Empty, _options.MaxInputCharacters) : new SanitizedMailBody(MailTextNormalizer.Normalize(body.Content), RemoveQuotedReplyAndFooter(MailTextNormalizer.Normalize(body.Content)))).DequotedText);
        value = RemoveUrls(MailTextNormalizer.Normalize(value));
        string text3 = $"From: {text}\nSubject: {text2}\nBody: ";
        int byteCount = Encoding.UTF8.GetByteCount(text3);
        if (byteCount > profile.MaxUtf8Bytes)
        {
            throw new InvalidOperationException("From and Subject exceed the content byte limit.");
        }
        string text4 = TruncateUtf8(value, profile.MaxUtf8Bytes - byteCount).TrimEnd();
        bool wasTruncated = !string.Equals(text4, value, StringComparison.Ordinal);
        string text5 = text3 + text4;
        string s = $"v{profile.ContentVersion}\n{text5}";
        string contentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        return new PreparedMailContent(text, text2, text4, text5, contentHash, wasTruncated);
    }

    public PreparedMailContent Prepare(string sender, string subject, MailBodyContent body, MailContentProfile profile)
    {
        return Prepare([new MailAddress(sender)], subject, body, profile);
    }

    private static string TruncateUtf8(string text, int maximumBytes)
    {
        int num = 0;
        int num2 = 0;
        foreach (Rune item in text.EnumerateRunes())
        {
            if (item.Utf8SequenceLength > maximumBytes - num)
            {
                break;
            }
            num += item.Utf8SequenceLength;
            num2 += item.Utf16SequenceLength;
        }
        if (num2 != text.Length)
        {
            return text.Substring(0, num2);
        }
        return text;
    }

    private static string FormatAddress(MailAddress value)
    {
        string text = MailTextNormalizer.NormalizeHeader(value.Address).Trim('<', '>', ' ');
        if (text.Length == 0)
        {
            return string.Empty;
        }
        string text2 = MailTextNormalizer.NormalizeHeader(value.DisplayName);
        if (text2.Length == 0)
        {
            return "<" + text + ">";
        }
        string text3 = text2.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return (text3.Any(delegate(char character)
        {
            switch (character)
            {
            case '"':
            case ',':
            case ':':
            case ';':
            case '<':
            case '>':
            case '@':
                return true;
            default:
                return false;
            }
        }) ? ("\"" + text3 + "\"") : text3) + " <" + text + ">";
    }

    private static string RemoveUrls(string value)
    {
        return MailTextNormalizer.Normalize(Url().Replace(value, string.Empty));
    }

    private static string RemoveQuotedReplyAndFooter(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }
        string[] array = value.Split('\n');
        int count = array.Length;
        for (int i = 0; i < array.Length; i++)
        {
            string text = array[i].Trim();
            if (QuotedReplySeparator().IsMatch(text) || text.StartsWith('>'))
            {
                count = i;
                break;
            }
            if (i >= Math.Max(1, array.Length / 2) && FooterSeparator().IsMatch(text))
            {
                count = i;
                break;
            }
        }
        return MailTextNormalizer.Normalize(string.Join('\n', array.Take(count)));
    }

    [GeneratedRegex("(?i)\\b(?:https?://|www\\.)[^\\s<>]+|\\bmailto:[^\\s<>]+")]
    private static partial Regex Url();

    [GeneratedRegex("(?i)^(?:-{2,}\\s*(?:original|forwarded) message\\s*-{2,}|on .{0,240} wrote:|from:\\s+.+|sent:\\s+.+|to:\\s+.+|subject:\\s+.+)$")]
    private static partial Regex QuotedReplySeparator();

    [GeneratedRegex("(?i)^(?:--|sent from my |get outlook for|unsubscribe\\b|manage (?:your )?preferences\\b|confidentiality notice\\b|best regards[,]?$|kind regards[,]?$|regards[,]?$)")]
    private static partial Regex FooterSeparator();
}
