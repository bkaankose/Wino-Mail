#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using Wino.Mail.Contracts.Flow;
using Wino.Services.ContentProcessing;
using Wino.Tuval.Dom;
using Wino.Tuval.Extraction;
using Wino.Tuval.Html;
using Wino.Tuval.Policy;
using Wino.Tuval.Primitives;

namespace Wino.Services.Briefing;

/// <summary>A link of the mail: the number, text and site the server sees, and the address only the device keeps.</summary>
public sealed record MailFlowMailLink(int Number, string Text, string Site, Uri Address);

/// <summary>What the mail flow reads from one MIME message besides its body. Kept in memory for one request only.</summary>
public sealed record MailFlowMailContent(
    (string Name, string Address) From,
    IReadOnlyList<(string Name, string Address)> To,
    IReadOnlyList<(string Name, string Address)> Cc,
    IReadOnlyList<MailFlowMailLink> Links);

/// <summary>
/// Reads the people and the numbered web links of a message through the renderer's content layer. Only the link text
/// and site leave the device; an action names its link by number and the device maps it back to the address.
/// </summary>
public static partial class MailFlowMailReader
{
    private const int MaxRecipients = 100;

    private static readonly MailTextTools TextTools = new();

    public static MailFlowMailContent Read(MimeMessage message)
    {
        var html = message.HtmlBody;
        var links = new List<MailFlowMailLink>();
        if (!string.IsNullOrWhiteSpace(html))
        {
            try
            {
                ReadLinks(HtmlParser.ParseDocument(html), links);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A document the parser cannot read has no anchor links; its written addresses still count.
            }
        }

        var content = !string.IsNullOrWhiteSpace(html)
            ? HtmlMailContent.FromHtml(html)
            : HtmlMailContent.FromPlainText(message.TextBody ?? string.Empty);
        ReadWrittenLinks(TextTools.GetCurrentMessageText(content) ?? string.Empty, links);

        var from = message.From.Mailboxes.FirstOrDefault();
        return new MailFlowMailContent(
            (from?.Name ?? string.Empty, from?.Address ?? string.Empty),
            People(message.To),
            People(message.Cc),
            links);
    }

    private static (string Name, string Address)[] People(InternetAddressList list)
        => list.Mailboxes
            .Where(static mailbox => !string.IsNullOrWhiteSpace(mailbox.Address))
            .Take(MaxRecipients)
            .Select(static mailbox => (mailbox.Name ?? string.Empty, mailbox.Address))
            .ToArray();

    private static readonly LinkPolicy UnwrapPolicy = MailPolicy.Default.Links with { UnwrapRedirectsOnActivation = true };

    /// <summary>
    /// The address the reader opens for a link: a wrapped link such as an Outlook safe link gives its target, so the site
    /// name, the https check and the opened address all use the real site.
    /// </summary>
    public static Uri Unwrap(Uri address)
    {
        var link = LinkResolver.Resolve(address.AbsoluteUri, UnwrapPolicy);
        return link.Kind == LinkKind.Web
               && Uri.TryCreate(link.Effective, UriKind.Absolute, out var target)
               && (target.Scheme == Uri.UriSchemeHttps || target.Scheme == Uri.UriSchemeHttp)
            ? target
            : address;
    }

    public static string SiteOf(Uri uri)
        => uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

    private static void ReadLinks(Document document, List<MailFlowMailLink> links)
    {
        if (!document.Atoms.TryGet("href", out var href))
            return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (links.Count >= MailFlowLimits.MaxLinks)
                return;

            if (!string.Equals(document.Atoms.GetString(element.LocalName), "a", StringComparison.OrdinalIgnoreCase))
                continue;

            var address = element.GetAttribute(href)?.Trim();
            if (string.IsNullOrEmpty(address)
                || !Uri.TryCreate(address, UriKind.Absolute, out var wrapped)
                || (wrapped.Scheme != Uri.UriSchemeHttps && wrapped.Scheme != Uri.UriSchemeHttp))
            {
                continue;
            }

            var uri = Unwrap(wrapped);
            if (!seen.Add(uri.AbsoluteUri))
                continue;

            var site = Cut(SiteOf(uri), MailFlowLimits.MaxSiteChars);
            var text = Cut(Collapse(TextOf(element)), MailFlowLimits.MaxLinkTextChars);
            links.Add(new MailFlowMailLink(links.Count + 1, text.Length > 0 ? text : site, site, uri));
        }
    }

    /// <summary>A plain-text mail has no anchors, so its written https addresses become numbered links too.</summary>
    private static void ReadWrittenLinks(string text, List<MailFlowMailLink> links)
    {
        var known = links.Select(static link => link.Address.AbsoluteUri).ToHashSet(StringComparer.Ordinal);
        foreach (Match match in Url().Matches(text))
        {
            if (links.Count >= MailFlowLimits.MaxLinks)
                return;

            if (!Uri.TryCreate(match.Value.TrimEnd('.', ',', ')', '>', ';'), UriKind.Absolute, out var written))
                continue;

            var uri = Unwrap(written);
            if (uri.Scheme != Uri.UriSchemeHttps || !known.Add(uri.AbsoluteUri))
                continue;

            var site = Cut(SiteOf(uri), MailFlowLimits.MaxSiteChars);
            links.Add(new MailFlowMailLink(links.Count + 1, site, site, uri));
        }
    }

    private static string TextOf(Node node)
    {
        var builder = new StringBuilder();
        Append(node, builder, 0);
        return builder.ToString();

        static void Append(Node node, StringBuilder builder, int depth)
        {
            if (depth > 32 || builder.Length > MailFlowLimits.MaxLinkTextChars * 2)
                return;

            for (var child = node.FirstChild; child is not null; child = child.NextSibling)
            {
                if (child is Text text)
                    builder.Append(text.Data).Append(' ');
                else
                    Append(child, builder, depth + 1);
            }
        }
    }

    private static string Collapse(string text) => Whitespace().Replace(text, " ").Trim();

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
