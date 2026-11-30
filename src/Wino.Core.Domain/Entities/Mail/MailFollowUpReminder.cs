#nullable enable
using System;
using SQLite;
using Wino.Core.Domain.Extensions;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// A message the user sent and wants to hear back about by <see cref="DueAtUtc"/>. One row per account and MIME
/// Message-ID. A row armed from the composer is unbound (<see cref="SentAtUtc"/> null) until the sent copy is stored;
/// a reply from someone else deletes the row, and a row that comes due without one becomes a follow-up snooze row.
/// </summary>
public class MailFollowUpReminder
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid MailAccountId { get; set; }

    /// <summary>The Message-ID without angle brackets, as <see cref="MailHeaderExtensions.NormalizeMessageId"/> stores it.</summary>
    public string? MessageId { get; set; }

    public string? ThreadId { get; set; }

    [Indexed]
    public DateTime DueAtUtc { get; set; }

    /// <summary>When the sent copy was stored; null while the message has not reached the Sent folder.</summary>
    public DateTime? SentAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    [Ignore]
    public bool IsBound => SentAtUtc.HasValue;

    public MailFollowUpReminder Clone() => (MailFollowUpReminder)MemberwiseClone();

    public bool IsDue(DateTime nowUtc) => DueAtUtc <= nowUtc;

    /// <summary>True when <paramref name="mail"/> is a copy of the watched message.</summary>
    public bool Matches(Guid accountId, MailCopy mail)
    {
        if (mail == null || accountId != MailAccountId || string.IsNullOrEmpty(MessageId)) return false;

        return string.Equals(MessageId, MailHeaderExtensions.NormalizeMessageId(mail.MessageId), StringComparison.OrdinalIgnoreCase);
    }
}
