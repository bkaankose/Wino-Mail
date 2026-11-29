using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>A conversation the user ignores: its new mail is archived and marked as read when it arrives.</summary>
public class IgnoredMailThread
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed(Name = "IX_IgnoredMailThread_AccountThread", Order = 1, Unique = true)]
    public Guid MailAccountId { get; set; }

    [Indexed(Name = "IX_IgnoredMailThread_AccountThread", Order = 2, Unique = true)]
    public string ThreadId { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
