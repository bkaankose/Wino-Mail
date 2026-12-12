#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// Pulls the details a report of suspicious mail may carry out of a message on the device: link hosts, a practice-email
/// token, and a hash that identifies the message without sending its Message-ID. Never the message text.
/// </summary>
public static class ReportMetadata
{
    public const int MaxLinkDomains = 20;
    public const int MaxAttachmentNames = 20;

    private static readonly Regex HrefPattern = new(@"href\s*=\s*[""']?\s*(https?://[^""'\s>]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PlainUrlPattern = new(@"https?://[^\s<>""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Every http(s) link address found in the HTML and plain-text bodies, in order, without duplicates. Links a mail
    /// gateway rewrote are unwrapped to their real address.
    /// </summary>
    public static List<string> FindLinks(string? htmlBody, string? textBody)
    {
        var links = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Add(string value)
        {
            var link = LinkWrappers.Unwrap(System.Net.WebUtility.HtmlDecode(value).Trim().TrimEnd('.', ',', ')', ';'));
            if (link.Length > 0 && seen.Add(link))
                links.Add(link);
        }

        if (!string.IsNullOrEmpty(htmlBody))
        {
            foreach (Match match in HrefPattern.Matches(htmlBody))
                Add(match.Groups[1].Value);
        }

        if (!string.IsNullOrEmpty(textBody))
        {
            foreach (Match match in PlainUrlPattern.Matches(textBody))
                Add(match.Value);
        }

        return links;
    }

    /// <summary>Distinct lower-case punycode hosts of <paramref name="links"/>, at most <see cref="MaxLinkDomains"/>; never paths.</summary>
    public static List<string> LinkDomains(IEnumerable<string> links)
    {
        var domains = new List<string>();
        foreach (var link in links)
        {
            if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                continue;

            var host = uri.IdnHost.Trim('[', ']').TrimEnd('.').ToLowerInvariant();
            if (host.Length == 0 || domains.Contains(host))
                continue;

            domains.Add(host);
            if (domains.Count >= MaxLinkDomains)
                break;
        }

        return domains;
    }

    /// <summary>
    /// The practice token of the first link that starts with <paramref name="simulationLinkPrefix"/>: the path segment
    /// right after the prefix. Null when no link is a practice link, or the link is the untracked preview.
    /// </summary>
    public static string? FindSimulationToken(IEnumerable<string> links, string? simulationLinkPrefix)
    {
        if (string.IsNullOrWhiteSpace(simulationLinkPrefix))
            return null;

        var prefix = simulationLinkPrefix.Trim();
        foreach (var link in links)
        {
            if (!link.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var rest = link[prefix.Length..].TrimStart('/');
            var end = rest.IndexOfAny(['/', '?', '#']);
            var token = end < 0 ? rest : rest[..end];

            // "preview" and "preview-{template}" are an admin's untracked "Send to me" copies, not practice tokens.
            if (token.Length >= 16 && !token.StartsWith("preview", StringComparison.OrdinalIgnoreCase))
                return token;
        }

        return null;
    }

    /// <summary>
    /// SHA-256 hex of the Message-ID, so the organization can spot the same message reported twice without learning it.
    /// Messages without one hash the sender, date and subject instead.
    /// </summary>
    public static string MessageKey(string? messageId, string? sender, DateTimeOffset date, string? subject)
    {
        var source = !string.IsNullOrWhiteSpace(messageId)
            ? messageId.Trim().Trim('<', '>')
            : $"{sender?.Trim().ToLowerInvariant()}|{date.ToUniversalTime():O}|{subject?.Trim()}";

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)));
    }
}
