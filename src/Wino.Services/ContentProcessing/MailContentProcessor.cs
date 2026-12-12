#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Wino.Mail.Contracts.Content;
using Wino.Tuval.Extraction;
using Wino.Tuval.Primitives;

namespace Wino.Services.ContentProcessing;

public sealed partial class MailContentProcessor
{
    // Mixed into every content hash next to the profile's version. Hashes made before the body text came from Tuval
    // have no such line, so old and new artifacts can never share a hash.
    private const string ClientContentVersion = "tuval-1";

    private readonly MailTextTools _textTools = new();

    /// <summary>The longest current-message text the on-device model reads, in characters (Wino.AI's own cap).</summary>
    public const int MaxLocalBodyLength = 64_000;

    public PreparedMailContent Prepare(IReadOnlyList<MailAddress> from, string subject, MailBodyContent body, MailContentProfile profile)
        => Prepare(from, subject, GetBodyText(body), profile);

    /// <summary>
    /// The content Wino Intelligence would receive, with its unchanged hash, and the whole current-message text (links
    /// removed, normalized, at most <see cref="MaxLocalBodyLength"/> characters) for the on-device model.
    /// </summary>
    public (PreparedMailContent Prepared, string FullBody) PrepareForLocalAnalysis(
        IReadOnlyList<MailAddress> from, string subject, MailBodyContent body, MailContentProfile profile)
    {
        var bodyText = GetBodyText(body);
        var prepared = Prepare(from, subject, bodyText, profile);
        return (prepared, bodyText.Length > MaxLocalBodyLength ? bodyText[..MaxLocalBodyLength].TrimEnd() : bodyText);
    }

    private string GetBodyText(MailBodyContent body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var content = body.Content ?? string.Empty;
        var bodyText = _textTools.GetCurrentMessageText(body.Format == MailBodyFormat.Html
            ? HtmlMailContent.FromHtml(content)
            : HtmlMailContent.FromPlainText(content));

        // The classifier was trained on bodies without links; addresses carry no meaning for it.
        return MailTextNormalizer.Normalize(Url().Replace(MailTextNormalizer.Normalize(bodyText), string.Empty));
    }

    private static PreparedMailContent Prepare(IReadOnlyList<MailAddress> from, string subject, string bodyText, MailContentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(profile);
        profile.Validate();

        var sender = string.Join(", ", from.Select(FormatAddress).Where(static address => address.Length > 0));
        var normalizedSubject = MailTextNormalizer.NormalizeHeader(subject);

        var prefix = $"From: {sender}\nSubject: {normalizedSubject}\nBody: ";
        var prefixBytes = Encoding.UTF8.GetByteCount(prefix);
        if (prefixBytes > profile.MaxUtf8Bytes)
            throw new InvalidOperationException("From and Subject exceed the content byte limit.");

        var truncatedBody = TruncateUtf8(bodyText, profile.MaxUtf8Bytes - prefixBytes).TrimEnd();
        var hashInput = $"{ClientContentVersion}\nv{profile.ContentVersion}\n{prefix}{truncatedBody}";
        var contentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(hashInput)));
        return new PreparedMailContent(sender, normalizedSubject, truncatedBody, contentHash);
    }

    private static string TruncateUtf8(string text, int maximumBytes)
    {
        var bytes = 0;
        var characters = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Utf8SequenceLength > maximumBytes - bytes)
                break;

            bytes += rune.Utf8SequenceLength;
            characters += rune.Utf16SequenceLength;
        }

        return characters == text.Length ? text : text[..characters];
    }

    private static string FormatAddress(MailAddress value)
    {
        var address = MailTextNormalizer.NormalizeHeader(value.Address).Trim('<', '>', ' ');
        if (address.Length == 0)
            return string.Empty;

        var displayName = MailTextNormalizer.NormalizeHeader(value.DisplayName);
        if (displayName.Length == 0)
            return "<" + address + ">";

        var escaped = displayName.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        var needsQuotes = escaped.Any(static character => character is '"' or ',' or ':' or ';' or '<' or '>' or '@');
        return (needsQuotes ? "\"" + escaped + "\"" : escaped) + " <" + address + ">";
    }

    [GeneratedRegex("(?i)\\b(?:https?://|www\\.)[^\\s<>]+|\\bmailto:[^\\s<>]+")]
    private static partial Regex Url();
}
