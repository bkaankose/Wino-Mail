#nullable enable
using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// A draft that Wino sends itself at <see cref="SendAtUtc"/>, for an account whose server cannot hold a message
/// until a time. One row per draft, keyed by <see cref="MailCopy.UniqueId"/>. A failed send keeps the row with
/// <see cref="FailedAtUtc"/> set and the draft stays where it is.
/// </summary>
public class ScheduledSend
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid MailAccountId { get; set; }

    [Indexed]
    public Guid MailUniqueId { get; set; }

    [Indexed]
    public DateTime SendAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? FailedAtUtc { get; set; }

    public string? LastError { get; set; }

    [Ignore]
    public bool IsFailed => FailedAtUtc.HasValue;

    public bool IsDue(DateTime nowUtc) => SendAtUtc <= nowUtc;

    public ScheduledSend Clone() => (ScheduledSend)MemberwiseClone();
}
