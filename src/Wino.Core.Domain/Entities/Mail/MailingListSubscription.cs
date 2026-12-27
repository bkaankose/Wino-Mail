#nullable enable
using System;
using SQLite;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// A sender whose mail has a List-Unsubscribe header, and whether the user unsubscribed. Kept on this device only.
/// The addresses to unsubscribe with come from the newest mail of the list at the last scan.
/// </summary>
public class MailingListSubscription
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed(Name = "IX_MailingListSubscription_Identity", Order = 1, Unique = true)]
    public Guid MailAccountId { get; set; }

    /// <summary>Trimmed and in lower case.</summary>
    [Indexed(Name = "IX_MailingListSubscription_Identity", Order = 2, Unique = true)]
    public string SenderAddress { get; set; } = string.Empty;

    /// <summary>The List-Id header; empty when the list sends none.</summary>
    [Indexed(Name = "IX_MailingListSubscription_Identity", Order = 3, Unique = true)]
    public string ListId { get; set; } = string.Empty;

    public string SenderName { get; set; } = string.Empty;

    /// <summary>
    /// The one-click address (RFC 8058), stored only when a DKIM signature of the mail covers the unsubscribe headers.
    /// </summary>
    public string? OneClickUrl { get; set; }

    public string? WebUrl { get; set; }

    public string? MailtoUri { get; set; }

    /// <summary>The recipients of <see cref="MailtoUri"/>, separated by commas.</summary>
    public string? MailRecipients { get; set; }

    public string? MailSubject { get; set; }

    public string? MailBody { get; set; }

    /// <summary>The account's own address the newest mail was sent to; null when the mail names none.</summary>
    public string? RecipientAddress { get; set; }

    public DateTime LastMailDateUtc { get; set; }

    public MailingListStatus Status { get; set; }

    public DateTime? UnsubscribedAtUtc { get; set; }
}
