#nullable enable
using System.Collections.Generic;
using MimeKit;

namespace Wino.Services.Models.MailItem;

public enum ReadReceiptConsentIssue
{
    None,

    /// <summary>The receipt address is not the message's Return-Path, or the message has no Return-Path.</summary>
    AddressDiffersFromReturnPath,

    MultipleAddresses
}

/// <param name="Addresses">The Disposition-Notification-To mailboxes the receipt goes to.</param>
/// <param name="MessageId">The original's normalized Message-ID, the key of the stored answer.</param>
/// <param name="ConsentIssue">Why RFC 8098 section 2.1 requires asking the user even when receipts are always sent.</param>
public sealed record ReadReceiptRequestInfo(List<MailboxAddress> Addresses, string MessageId, ReadReceiptConsentIssue ConsentIssue)
{
    public bool RequiresConfirmation => ConsentIssue != ReadReceiptConsentIssue.None;
}