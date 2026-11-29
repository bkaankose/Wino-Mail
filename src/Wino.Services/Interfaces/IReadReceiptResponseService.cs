#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Interfaces;

/// <summary>
/// Answers to read-receipt requests (RFC 8098): whether a received message may get a receipt, the stored answers, and
/// the disposition notification itself. Sending goes through the request pipeline; a sent receipt is stored by the
/// synchronizer's change processor once the server accepted it.
/// </summary>
public interface IReadReceiptResponseService
{
    /// <summary>
    /// The read-receipt request of <paramref name="message"/>, or null when it must not be answered: no valid
    /// Disposition-Notification-To, no Message-ID, a draft, a message in Junk, Sent, Drafts or Deleted, the user's own
    /// message, list or automatic mail, or a receipt or report itself. Whether the provider can send receipts
    /// (<c>MailProviderTraits.SendsReadReceipts</c>) is the caller's check.
    /// </summary>
    ReadReceiptRequestInfo? Evaluate(MimeMessage message, MailCopy mailCopy, IReadOnlyCollection<string> ownAddresses);

    Task<bool> IsAnsweredAsync(Guid accountId, string messageId);

    /// <summary>Stores a declined request. Nothing is sent, so there is nothing for a server to confirm.</summary>
    Task SaveDeclinedAsync(Guid accountId, string messageId);

    /// <summary>Stores a sent receipt. Called only after the server accepted it.</summary>
    Task SaveSentAsync(Guid accountId, string messageId);

    MimeMessage BuildReceipt(MimeMessage original, ReadReceiptRequestInfo request, MailboxAddress from, bool isAutomatic);
}