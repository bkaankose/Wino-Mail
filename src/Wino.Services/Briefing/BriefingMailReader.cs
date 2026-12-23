#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using Wino.Core.Domain.Misc;
using Wino.Services.ContentProcessing;
using Wino.Services.Extensions;
using Wino.Tuval.Dom;
using Wino.Tuval.Extraction;
using Wino.Tuval.Html;
using Wino.Tuval.Policy;
using Wino.Tuval.Primitives;

namespace Wino.Services.Briefing;

/// <summary>A link of the mail: the number and text the server sees, and the address only the device keeps.</summary>
internal sealed record BriefingMailLink(int Number, string Text, string Site, Uri Address);

/// <summary>The web action a sender declared in the mail's schema.org data.</summary>
internal sealed record BriefingSchemaAction(string Kind, Uri Address);

/// <summary>What the briefing reads from one MIME message. Kept in memory for one request only.</summary>
internal sealed record BriefingMailContent(
    (string Name, string Address) From,
    IReadOnlyList<(string Name, string Address)> To,
    IReadOnlyList<(string Name, string Address)> Cc,
    string Subject,
    string Text,
    IReadOnlyList<(string? Name, string? ContentType)> Attachments,
    IReadOnlyList<BriefingMailLink> Links,
    BriefingSchemaAction? SchemaAction,
    IReadOnlyList<(string Label, string Value)> Values,
    bool Automatic,
    bool ListUnsubscribe);

/// <summary>
/// Reads a message for the briefing through the renderer's content layer: the current-message text with addresses
/// replaced by "[link]", a numbered list of the web links (text and site only leave the device), attachment names and
/// types, the sender's schema.org action and the values a user may want to copy.
/// </summary>
internal static partial class BriefingMailReader
{
    public const int MaxTextChars = 4000;
    private const int MaxLinkTextChars = 200;
    private const int MaxLinks = 40;
    private const int MaxAttachments = 30;
    private const int MaxRecipients = 100;

    private static readonly MailTextTools TextTools = new();

    public static BriefingMailContent Read(MimeMessage message)
    {
        var html = message.HtmlBody;
        var content = !string.IsNullOrWhiteSpace(html)
            ? HtmlMailContent.FromHtml(html)
            : HtmlMailContent.FromPlainText(message.TextBody ?? string.Empty);
        var links = new List<BriefingMailLink>();
        BriefingSchemaAction? schemaAction = null;
        var values = new List<(string Label, string Value)>();
        if (!string.IsNullOrWhiteSpace(html))
        {
            try
            {
                var document = HtmlParser.ParseDocument(html);
                ReadLinks(document, links);
                ReadStructuredData(document, ref schemaAction, values);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A document the parser cannot read has no links or structured data; its text still counts.
            }
        }

        var numbers = links.ToDictionary(static link => link.Address.AbsoluteUri, static link => link.Number, StringComparer.Ordinal);
        var text = TextTools.GetCurrentMessageText(content) ?? string.Empty;
        // A plain-text mail has no anchors, so its written https addresses become its numbered links.
        text = Url().Replace(text, match =>
        {
            if (!Uri.TryCreate(match.Value.TrimEnd('.', ',', ')', '>', ';'), UriKind.Absolute, out var written))
                return "[link]";

            var uri = Unwrap(written);

            if (numbers.TryGetValue(uri.AbsoluteUri, out var number))
                return $"[link {number}]";

            if (uri.Scheme != Uri.UriSchemeHttps || links.Count >= MaxLinks)
                return "[link]";

            var site = SiteOf(uri);
            number = links.Count + 1;
            links.Add(new BriefingMailLink(number, site, site, uri));
            numbers[uri.AbsoluteUri] = number;
            return $"[link {number}]";
        });
        text = MailTextNormalizer.Normalize(text);
        if (text.Length > MaxTextChars)
            text = text[..MaxTextChars];

        if ((VerificationCodeExtractor.TryExtract(text) ?? VerificationCodeExtractor.TryExtract(message.Subject)) is { } code)
            values.Insert(0, (SignInWords().IsMatch(message.Subject + "\n" + text) ? "signin" : "code", code));

        var from = message.From.Mailboxes.FirstOrDefault();
        return new BriefingMailContent(
            (from?.Name ?? string.Empty, from?.Address ?? string.Empty),
            People(message.To),
            People(message.Cc),
            message.Subject ?? string.Empty,
            text,
            message.GetMailAttachments()
                .Take(MaxAttachments)
                .Select(static part => ((string?)part.FileName, (string?)part.ContentType.MimeType))
                .ToArray(),
            links,
            schemaAction,
            values,
            IsAutomatic(message),
            message.Headers.Contains(HeaderId.ListUnsubscribe));
    }

    /// <summary>Precedence bulk, list or junk, or an Auto-Submitted value other than "no".</summary>
    private static bool IsAutomatic(MimeMessage message)
    {
        var precedence = message.Headers[HeaderId.Precedence]?.Trim();
        if (precedence is { Length: > 0 } && (precedence.Equals("bulk", StringComparison.OrdinalIgnoreCase)
            || precedence.Equals("list", StringComparison.OrdinalIgnoreCase)
            || precedence.Equals("junk", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var autoSubmitted = message.Headers["Auto-Submitted"]?.Trim();
        return autoSubmitted is { Length: > 0 } && !autoSubmitted.Equals("no", StringComparison.OrdinalIgnoreCase);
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

    private static void ReadLinks(Document document, List<BriefingMailLink> links)
    {
        if (!document.Atoms.TryGet("href", out var href))
            return;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in TreeOrder.Descendants(document))
        {
            if (links.Count >= MaxLinks)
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

            var site = SiteOf(uri);
            var text = Collapse(TextOf(element));
            if (text.Length > MaxLinkTextChars)
                text = text[..MaxLinkTextChars];

            links.Add(new BriefingMailLink(links.Count + 1, text.Length > 0 ? text : site, site, uri));
        }
    }

    public static string SiteOf(Uri uri)
        => uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

    private static string TextOf(Node node)
    {
        var builder = new StringBuilder();
        Append(node, builder, 0);
        return builder.ToString();

        static void Append(Node node, StringBuilder builder, int depth)
        {
            if (depth > 32 || builder.Length > MaxLinkTextChars * 2)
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

    private static void ReadStructuredData(Document document, ref BriefingSchemaAction? action, List<(string Label, string Value)> values)
    {
        var blocks = new List<string>();
        if (document.Atoms.TryGet("type", out var typeAtom))
        {
            foreach (var element in TreeOrder.Descendants(document))
            {
                if (string.Equals(document.Atoms.GetString(element.LocalName), "script", StringComparison.OrdinalIgnoreCase)
                    && element.GetAttribute(typeAtom)?.Trim().Equals("application/ld+json", StringComparison.OrdinalIgnoreCase) == true)
                {
                    blocks.Add(TextOf(element));
                }
            }
        }

        var result = StructuredDataReader.Read(blocks, document);
        foreach (var item in result.Items)
            Visit(item, ref action, values, 0);
    }

    private static void Visit(StructuredItem item, ref BriefingSchemaAction? action, List<(string Label, string Value)> values, int depth)
    {
        if (depth > 8)
            return;

        var type = item.Type;
        switch (type)
        {
            case "ParcelDelivery":
                action ??= Action("track", Text(item, "trackingUrl"));
                AddValue(values, "tracking", Text(item, "trackingNumber"));
                break;
            case "Order":
                AddValue(values, "order", Text(item, "orderNumber"));
                break;
            case "Invoice":
                AddValue(values, "invoice", Text(item, "confirmationNumber"));
                break;
            case "TrackAction" or "PayAction" or "CheckInAction" or "ViewAction" or "ConfirmAction" or "SaveAction" or "RsvpAction":
                action ??= Action(type switch
                {
                    "TrackAction" => "track",
                    "PayAction" => "pay",
                    "CheckInAction" => "checkin",
                    _ => "link",
                }, Target(item));
                break;
            default:
                if (type.EndsWith("Reservation", StringComparison.Ordinal))
                {
                    action ??= Action("checkin", Text(item, "checkinUrl"));
                    AddValue(values, "booking", Text(item, "reservationNumber"));
                }

                break;
        }

        foreach (var property in item.Properties)
        {
            foreach (var nested in Items(property.Value))
                Visit(nested, ref action, values, depth + 1);
        }
    }

    private static BriefingSchemaAction? Action(string kind, string? address)
        => address is { Length: > 0 }
           && Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps
            ? new BriefingSchemaAction(kind, uri)
            : null;

    private static string? Target(StructuredItem action)
    {
        foreach (var property in action.Properties)
        {
            if (property.Name is not ("target" or "url"))
                continue;

            switch (property.Value)
            {
                case StructuredValue.Text text:
                    return text.Value;
                case StructuredValue.Item { Value: var entryPoint }:
                    return Text(entryPoint, "urlTemplate") ?? Text(entryPoint, "url");
                case StructuredValue.List list:
                    foreach (var value in list.Values)
                    {
                        if (value is StructuredValue.Text listed)
                            return listed.Value;
                        if (value is StructuredValue.Item { Value: var listedEntry } && (Text(listedEntry, "urlTemplate") ?? Text(listedEntry, "url")) is { } address)
                            return address;
                    }

                    break;
            }
        }

        return null;
    }

    private static string? Text(StructuredItem item, string name)
        => item.Properties.FirstOrDefault(property => property.Name == name)?.Value switch
        {
            StructuredValue.Text text => text.Value,
            StructuredValue.Number number => number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => null,
        };

    private static IEnumerable<StructuredItem> Items(StructuredValue value)
    {
        switch (value)
        {
            case StructuredValue.Item item:
                yield return item.Value;
                break;
            case StructuredValue.List list:
                foreach (var nested in list.Values.OfType<StructuredValue.Item>())
                    yield return nested.Value;
                break;
        }
    }

    private static void AddValue(List<(string Label, string Value)> values, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || values.Count >= 8)
            return;

        var trimmed = value.Trim();
        if (trimmed.Length <= 64 && !values.Any(existing => existing.Value == trimmed))
            values.Add((label, trimmed));
    }

    // Only a code that signs in or verifies goes to the card on top; a booking or order code stays with its line.
    [GeneratedRegex(@"\b(verification|verify|one[- ]?time|otp|passcode|2fa|two[- ]factor|log[- ]?in|sign[- ]?in|security code|authenticat\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SignInWords();

    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Url();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
