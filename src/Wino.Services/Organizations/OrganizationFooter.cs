#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Cryptography;
using Serilog;
using Wino.Core.Domain.Models.Organizations;
using Wino.Services.Extensions;

namespace Wino.Services.Organizations;

/// <summary>
/// Appends the organization's outgoing mail footer to a finished message just before it is sent. The footer never
/// enters the editor or the stored draft. A send is never blocked: any failure leaves the message as it was.
/// </summary>
public static class OrganizationFooter
{
    private static readonly ILogger Logger = Log.ForContext(typeof(OrganizationFooter));
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    // Bidirectional overrides and isolates, zero-width characters, the word joiner, the BOM and other controls except
    // line breaks and tabs. The footer is admin text, so a reordering trick must not reach recipients.
    private static readonly Regex HiddenCharacters = new(@"[\u202A-\u202E\u2066-\u2069\u200B-\u200F\u2060\uFEFF\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex QuoteMarkers = new(@"^[ \t]*(?:>[ \t]?)+", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>
    /// Adds the footer to <paramref name="message"/> when the policy applies to its recipients. Returns true when the
    /// message was changed. Signed or encrypted bodies are left untouched.
    /// </summary>
    public static bool TryApply(MimeMessage? message, OrganizationState? state, IEnumerable<string>? ownAddresses)
    {
        if (message is null || state?.Footer is not { } footer || string.IsNullOrWhiteSpace(footer.Text))
            return false;

        try
        {
            var recipients = message.To.Mailboxes
                .Concat(message.Cc.Mailboxes)
                .Concat(message.Bcc.Mailboxes)
                .Select(mailbox => mailbox.Address);

            if (!state.ShouldAddFooter(recipients, ownAddresses))
                return false;

            if (message.Body is MultipartSigned or ApplicationPkcs7Mime or MultipartEncrypted)
            {
                Logger.Information("[Organization] The mail footer was not added because the message is already signed or encrypted.");
                return false;
            }

            var text = NormalizeFooter(footer.Text!);
            var htmlPart = FindTextPart(message, "html");
            var plainPart = FindTextPart(message, "plain");

            if (htmlPart is null && plainPart is null)
            {
                Logger.Warning("[Organization] The mail footer was not added because the message has no text body.");
                return false;
            }

            var visibleText = htmlPart is not null ? VisibleTextOfHtml(htmlPart.Text) : plainPart!.Text;
            if (EndsWithFooter(visibleText, text))
                return false;

            if (htmlPart is not null)
                htmlPart.SetText(Encoding.UTF8, AppendHtmlFooter(htmlPart.Text ?? string.Empty, text));

            if (plainPart is not null)
                plainPart.SetText(Encoding.UTF8, AppendPlainFooter(plainPart.Text ?? string.Empty, text));

            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.Warning(ex, "[Organization] The mail footer could not be added; the message is sent without it.");
            return false;
        }
    }

    private static TextPart? FindTextPart(MimeMessage message, string subtype)
        => message.BodyParts
            .OfType<TextPart>()
            .FirstOrDefault(part => !part.IsAttachment && part.ContentType.IsMimeType("text", subtype));

    private static string NormalizeFooter(string text)
        => HiddenCharacters.Replace(text.Replace("\r\n", "\n").Replace('\r', '\n'), string.Empty).Trim();

    private static string AppendPlainFooter(string body, string footer)
    {
        var trimmed = body.TrimEnd();
        var newLine = body.Contains("\r\n", StringComparison.Ordinal) || !body.Contains('\n') ? "\r\n" : "\n";
        return trimmed + newLine + newLine + footer.Replace("\n", newLine) + newLine;
    }

    private static string AppendHtmlFooter(string html, string footer)
    {
        var encodedLines = footer
            .Split('\n')
            .Select(line => WebUtility.HtmlEncode(line));

        var block = "<div style=\"margin-top:16px;padding-top:8px;border-top:1px solid #d0d0d0;color:#6b6b6b;font-size:11px;line-height:1.4;\">"
                    + string.Join("<br>", encodedLines)
                    + "</div>";

        var closingBody = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return closingBody >= 0
            ? html.Insert(closingBody, block)
            : html + block;
    }

    private static string VisibleTextOfHtml(string? html) => MailHtmlText.ToReadableText(html);

    private static bool EndsWithFooter(string? visibleText, string footer)
    {
        if (string.IsNullOrWhiteSpace(visibleText))
            return false;

        var body = Collapse(visibleText);
        var tail = Collapse(footer);
        return tail.Length > 0 && body.EndsWith(tail, StringComparison.Ordinal);
    }

    // Plain-text replies quote with "> "; the markers are dropped so a quoted footer still counts.
    private static string Collapse(string value)
        => Whitespace.Replace(QuoteMarkers.Replace(value, string.Empty), " ").Trim();
}
