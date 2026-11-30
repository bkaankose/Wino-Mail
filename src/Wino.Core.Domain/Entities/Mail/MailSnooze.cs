#nullable enable
using System;
using SQLite;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// A conversation hidden from its folders until <see cref="SnoozedUntilUtc"/>. One row per account and thread; a mail
/// without a thread is snoozed by its server id. The row stays after the time came, so the conversation shows in the
/// Back from snooze group until the user opens, moves or hides it.
/// </summary>
public class MailSnooze
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid MailAccountId { get; set; }

    public string? ThreadId { get; set; }

    /// <summary>The server id (<see cref="MailCopy.Id"/>) of a mail without a thread.</summary>
    public string? MailCopyId { get; set; }

    [Indexed]
    public DateTime SnoozedUntilUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>When a head without an operating-system schedule showed the wake notification.</summary>
    public DateTime? NotifiedAtUtc { get; set; }

    /// <summary>A follow-up row brings back a sent message nobody replied to; it is created already due.</summary>
    public MailSnoozeKind Kind { get; set; }

    public MailSnooze Clone() => (MailSnooze)MemberwiseClone();

    public bool IsDue(DateTime nowUtc) => SnoozedUntilUtc <= nowUtc;

    /// <summary>True when <paramref name="mail"/> belongs to the snoozed conversation.</summary>
    public bool Matches(Guid accountId, MailCopy mail)
    {
        if (mail == null || accountId != MailAccountId) return false;

        return !string.IsNullOrWhiteSpace(ThreadId)
            ? string.Equals(ThreadId, mail.ThreadId, StringComparison.Ordinal)
            : !string.IsNullOrWhiteSpace(MailCopyId) && string.Equals(MailCopyId, mail.Id, StringComparison.Ordinal);
    }
}
