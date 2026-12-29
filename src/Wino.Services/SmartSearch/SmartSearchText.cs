#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using MimeKit;
using Wino.Mail.Api.Contracts.Ai;
using Wino.Tuval.Extraction;
using Wino.Tuval.Extraction.Mime;
using Wino.Tuval.Mime;

namespace Wino.Services.SmartSearch;

/// <summary>
/// What Smart Search sends of one mail: its header line facts, attachment names, and the parts of its own text that hold
/// most of the search words. Quoted history, signatures, hidden text and attachment contents are never part of it.
/// </summary>
internal static class SmartSearchText
{
    // About 400 tokens. Two such parts for the best mails and one for the others answered as well as whole mails did.
    private const int PartCharacters = 1_600;
    private const int MaxBodyCharacters = 60_000;
    private const int MaxHeaderCharacters = 400;
    private const int MaxRecipientCharacters = 200;
    private const int MaxAttachments = 10;

    private static readonly MailTextTools TextTools = new();

    /// <summary>Null for an encrypted mail and one without readable content.</summary>
    public static SmartSearchMail? Create(MimeMessage message, IReadOnlyList<string> words, int parts, DateTime fallbackDateUtc)
    {
        var extract = MailExtractor.Extract(message, new MailExtractOptions { MaxBodyCharacters = 1 });
        if (extract.IsEncrypted)
            return null;

        string body;
        using (var content = MimeMailContent.Create(message))
            body = Tidy(TextTools.GetCurrentMessageText(content) ?? string.Empty);

        var date = (extract.Date ?? new DateTimeOffset(DateTime.SpecifyKind(fallbackDateUtc, DateTimeKind.Utc))).ToLocalTime();
        var attachments = string.Join("; ", extract.Attachments
            .Where(static attachment => !attachment.IsInline)
            .Take(MaxAttachments)
            .Select(static attachment => $"{attachment.FileName} ({attachment.MediaType}, {Math.Max(1, attachment.Size / 1024)} KB)"));
        return new SmartSearchMail(
            Cut(extract.Subject ?? string.Empty, MaxHeaderCharacters),
            Cut(People(extract, static role => role is MailPartyRole.From), MaxHeaderCharacters),
            Cut(People(extract, static role => role is MailPartyRole.To or MailPartyRole.Cc), MaxRecipientCharacters),
            date.ToString("yyyy-MM-dd dddd", CultureInfo.InvariantCulture),
            attachments.Length == 0 ? null : Cut(attachments, MaxHeaderCharacters),
            BestParts(body, words, parts));
    }

    /// <summary>The language the mail declares, as its primary subtag, or null.</summary>
    public static string? DeclaredLanguage(MimeMessage message)
    {
        var tag = MailExtractor.Extract(message, new MailExtractOptions { MaxBodyCharacters = 1 }).Language;
        var primary = tag?.Split('-', '_')[0].Trim().ToLowerInvariant();
        return primary is { Length: 2 } ? primary : null;
    }

    private static string People(MailExtract extract, Func<MailPartyRole, bool> wanted)
        => string.Join(", ", extract.Parties
            .Where(party => wanted(party.Role))
            .Take(10)
            .Select(static party => party.Name.Length > 0 ? $"{party.Name} <{party.Address}>" : party.Address));

    private static string BestParts(string body, IReadOnlyList<string> words, int count)
    {
        if (body.Length <= PartCharacters)
            return body;

        var parts = Split(body);
        var best = parts
            .Select((text, index) => (Text: text, Index: index, Matches: words.Count(word => text.Contains(word, StringComparison.CurrentCultureIgnoreCase))))
            .OrderByDescending(static part => part.Matches)
            .ThenBy(static part => part.Index)
            .Take(count)
            .OrderBy(static part => part.Index)
            .Select(static part => part.Text);
        return string.Join("\n...\n", best);
    }

    private static List<string> Split(string body)
    {
        var parts = new List<string>();
        var current = new StringBuilder();
        foreach (var line in body.Split('\n'))
        {
            foreach (var piece in Pieces(line))
            {
                if (current.Length > 0 && current.Length + piece.Length + 1 > PartCharacters)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                }

                if (current.Length > 0)
                    current.Append('\n');
                current.Append(piece);
            }
        }

        if (current.Length > 0)
            parts.Add(current.ToString());
        return parts;
    }

    private static IEnumerable<string> Pieces(string line)
    {
        while (line.Length > PartCharacters)
        {
            var space = line.LastIndexOf(' ', PartCharacters - 1);
            var cut = SafeLength(line, space > PartCharacters / 2 ? space : PartCharacters);
            yield return line[..cut];
            line = line[cut..].TrimStart();
        }

        if (line.Length > 0)
            yield return line;
    }

    // Blank runs and the invisible filler of newsletters cost money and mean nothing.
    private static string Tidy(string text)
    {
        var result = new StringBuilder(Math.Min(text.Length, MaxBodyCharacters));
        var pendingBreak = false;
        var pendingSpace = false;
        foreach (var c in text)
        {
            if (result.Length >= MaxBodyCharacters)
                break;

            if (c == '\n')
            {
                pendingBreak = true;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                pendingSpace = true;
                continue;
            }

            if (c == '\u034f' || (c != '\u200c' && c != '\u200d' && char.GetUnicodeCategory(c) == UnicodeCategory.Format))
                continue;

            if (result.Length > 0 && (pendingBreak || pendingSpace))
                result.Append(pendingBreak ? '\n' : ' ');
            pendingBreak = pendingSpace = false;
            result.Append(c);
        }

        if (result.Length > 0 && char.IsHighSurrogate(result[^1]))
            result.Length--;
        return result.ToString();
    }

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..SafeLength(text, max)];

    // Never cuts a pair of surrogates in two: half a pair is not valid JSON text.
    private static int SafeLength(string text, int length)
        => length > 1 && length < text.Length && char.IsHighSurrogate(text[length - 1]) ? length - 1 : length;
}
