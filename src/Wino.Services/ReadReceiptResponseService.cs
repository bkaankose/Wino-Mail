#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MimeKit;
using MimeKit.Utils;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Services.Extensions;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Services;

public sealed class ReadReceiptResponseService(IDatabaseService databaseService, IMessenger messenger)
    : BaseDatabaseService(databaseService, messenger), IReadReceiptResponseService
{
    private const string ReportingUserAgent = "Wino Mail";

    public ReadReceiptRequestInfo? Evaluate(MimeMessage message, MailCopy mailCopy, IReadOnlyCollection<string> ownAddresses)
    {
        if (message == null || mailCopy == null || !message.HasReadReceiptRequest())
            return null;

        if (mailCopy.IsDraft || mailCopy.AssignedFolder?.SpecialFolderType is SpecialFolderType.Junk or SpecialFolderType.Sent
                or SpecialFolderType.Draft or SpecialFolderType.Deleted)
        {
            return null;
        }

        var messageId = MailHeaderExtensions.NormalizeMessageId(message.MessageId ?? string.Empty);
        if (string.IsNullOrEmpty(messageId))
            return null;

        if (!InternetAddressList.TryParse(message.Headers[Constants.DispositionNotificationToHeader], out var requested))
            return null;

        var addresses = requested.Mailboxes
            .Where(mailbox => !string.IsNullOrWhiteSpace(mailbox.Address) && mailbox.Address.Contains('@'))
            .GroupBy(mailbox => mailbox.Address.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        if (addresses.Count == 0)
            return null;

        var isOwnMessage = message.From.Mailboxes.Any(mailbox => !string.IsNullOrWhiteSpace(mailbox.Address)
            && ownAddresses.Contains(mailbox.Address.Trim(), StringComparer.OrdinalIgnoreCase));

        if (isOwnMessage || IsListOrAutomaticMail(message) || IsReportOrReceipt(message))
            return null;

        return new ReadReceiptRequestInfo(addresses, messageId, GetConsentIssue(message, addresses));
    }

    public async Task<bool> IsAnsweredAsync(Guid accountId, string messageId)
    {
        var normalized = MailHeaderExtensions.NormalizeMessageId(messageId);
        if (string.IsNullOrEmpty(normalized))
            return false;

        var count = await Connection.Table<ReadReceiptResponse>()
            .Where(response => response.AccountId == accountId && response.MessageId == normalized)
            .CountAsync()
            .ConfigureAwait(false);

        return count > 0;
    }

    public Task SaveDeclinedAsync(Guid accountId, string messageId) => SaveAsync(accountId, messageId, ReadReceiptAnswer.Declined);

    public Task SaveSentAsync(Guid accountId, string messageId) => SaveAsync(accountId, messageId, ReadReceiptAnswer.Sent);

    private async Task SaveAsync(Guid accountId, string messageId, ReadReceiptAnswer answer)
    {
        var normalized = MailHeaderExtensions.NormalizeMessageId(messageId);
        if (string.IsNullOrEmpty(normalized))
            return;

        // The unique index on (AccountId, MessageId) makes the replace keep one answer per message.
        await Connection.InsertOrReplaceAsync(ReadReceiptResponse.Create(accountId, normalized, answer), typeof(ReadReceiptResponse)).ConfigureAwait(false);

        ReportUIChange(new ReadReceiptAnswerChanged(accountId, normalized, true, EntityUpdateSource.Server));
    }

    public MimeMessage BuildReceipt(MimeMessage original, ReadReceiptRequestInfo request, MailboxAddress from, bool isAutomatic)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(from);

        var originalSubject = original.Subject ?? string.Empty;
        var receipt = new MimeMessage
        {
            Subject = string.Format(Translator.ReadReceipt_Mdn_Subject, originalSubject),
            Date = DateTimeOffset.Now,
            MessageId = MimeUtils.GenerateMessageId(GetDomain(from.Address)),
            InReplyTo = request.MessageId
        };

        receipt.From.Add(from);
        receipt.To.AddRange(request.Addresses.Select(mailbox => new MailboxAddress(mailbox.Name, mailbox.Address)));
        receipt.References.Add(request.MessageId);
        receipt.Headers.Add(HeaderId.AutoSubmitted, "auto-replied");

        var explanation = new TextPart("plain")
        {
            Text = string.Format(Translator.ReadReceipt_Mdn_Body,
                                 from.Address,
                                 originalSubject,
                                 DateTimeOffset.Now.ToString("f", CultureInfo.CurrentCulture))
        };

        var notification = new MessageDispositionNotification();
        notification.Fields.Add("Reporting-UA", ReportingUserAgent);

        if (original.Headers["Original-Recipient"] is { Length: > 0 } originalRecipient)
            notification.Fields.Add("Original-Recipient", originalRecipient.Trim());

        notification.Fields.Add("Final-Recipient", $"rfc822; {from.Address}");
        notification.Fields.Add("Original-Message-ID", $"<{request.MessageId}>");
        notification.Fields.Add("Disposition", isAutomatic
            ? "manual-action/MDN-sent-automatically; displayed"
            : "manual-action/MDN-sent-manually; displayed");

        var report = new MultipartReport("disposition-notification") { explanation, notification };
        receipt.Body = report;

        return receipt;
    }

    // RFC 8098 section 2.1: without asking, a receipt only goes to the single address the message's Return-Path names.
    private static ReadReceiptConsentIssue GetConsentIssue(MimeMessage message, List<MailboxAddress> addresses)
    {
        if (addresses.Count > 1)
            return ReadReceiptConsentIssue.MultipleAddresses;

        var returnPath = message.Headers[HeaderId.ReturnPath]?.Trim().Trim('<', '>').Trim();

        return string.Equals(returnPath, addresses[0].Address.Trim(), StringComparison.OrdinalIgnoreCase)
            ? ReadReceiptConsentIssue.None
            : ReadReceiptConsentIssue.AddressDiffersFromReturnPath;
    }

    private static bool IsListOrAutomaticMail(MimeMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.Headers[HeaderId.ListId]))
            return true;

        var precedence = message.Headers[HeaderId.Precedence]?.Trim();
        if (precedence is not null && (precedence.Equals("bulk", StringComparison.OrdinalIgnoreCase)
                                       || precedence.Equals("list", StringComparison.OrdinalIgnoreCase)
                                       || precedence.Equals("junk", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var autoSubmitted = message.Headers[HeaderId.AutoSubmitted]?.Trim();
        return !string.IsNullOrEmpty(autoSubmitted) && !autoSubmitted.StartsWith("no", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsReportOrReceipt(MimeMessage message)
        => message.LooksLikeReadReceipt()
           || message.Body?.ContentType?.MimeType.Equals("multipart/report", StringComparison.OrdinalIgnoreCase) == true;

    private static string GetDomain(string address)
    {
        var at = address.LastIndexOf('@');
        return at >= 0 && at < address.Length - 1 ? address[(at + 1)..] : "localhost";
    }
}