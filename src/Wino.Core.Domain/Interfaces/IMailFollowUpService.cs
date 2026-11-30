#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// "Remind me if no reply": local reminders on sent messages. Nothing reaches a server. A reminder watches the stored
/// mail of its account; a reply from someone else removes it, and when its time comes without one the conversation
/// returns through the snooze service as a follow-up. A reminder only fires for an account that synchronized
/// successfully since Wino started, so a reply that has not been downloaded yet does not count as missing.
/// Every change is reported as a MailFollowUpChanged message.
/// </summary>
public interface IMailFollowUpService
{
    /// <summary>Loads the rows once and arms the timer. Safe to call again.</summary>
    Task InitializeAsync();

    /// <summary>True when any reminder is waiting. Valid after <see cref="InitializeAsync"/>.</summary>
    bool HasAny { get; }

    /// <summary>The reminder on the message <paramref name="mail"/> is a copy of, from memory; null when there is none.</summary>
    MailFollowUpReminder? Find(MailCopy mail);

    /// <summary>Sets or moves the reminder on a sent message. Null when someone already replied, and nothing is stored.</summary>
    Task<MailFollowUpReminder?> SetAsync(MailCopy sentMail, DateTime dueUtc);

    /// <summary>Arms a reminder for a message that is being sent; it binds when its sent copy is stored.</summary>
    Task ArmOutgoingAsync(Guid accountId, string messageId, string? threadId, DateTime dueUtc);

    /// <summary>Removes the reminder of a message that is not sent after all.</summary>
    Task CancelOutgoingAsync(Guid accountId, string messageId);

    /// <summary>Removes the reminders of the messages of <paramref name="mails"/> and returns them as they were, for an undo.</summary>
    Task<IReadOnlyList<MailFollowUpReminder>> CancelAsync(IEnumerable<MailCopy> mails);

    /// <summary>Restores rows exactly as they were, for an undo.</summary>
    Task RestoreAsync(IReadOnlyList<MailFollowUpReminder> rows);

    /// <summary>Binds a reminder to its stored sent copy, or removes reminders the stored mail replies to.</summary>
    Task ObserveStoredMailAsync(MailCopy mail);

    /// <summary>Deletes bound reminders whose message has no copy left outside Deleted and Junk.</summary>
    Task RemoveOrphansAsync();
}
