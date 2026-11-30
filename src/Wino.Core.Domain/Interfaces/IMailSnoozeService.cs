#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Local snooze state of conversations. Nothing reaches a server: the rows hide a conversation from its folders until
/// its time and list it in the Back from snooze group afterwards. Every change is reported as a MailSnoozeChanged
/// message, and the service raises the Woke change itself when a snooze time comes while the app runs.
/// </summary>
public interface IMailSnoozeService
{
    /// <summary>Loads the rows once and arms the wake timer. Safe to call again.</summary>
    Task InitializeAsync();

    /// <summary>True when any conversation is snoozed or back from snooze. Valid after <see cref="InitializeAsync"/>.</summary>
    bool HasAny { get; }

    /// <summary>The row of the conversation <paramref name="mail"/> belongs to, from memory; null when it is not snoozed.</summary>
    MailSnooze? Find(MailCopy mail);

    /// <summary>Every row, active and due.</summary>
    Task<IReadOnlyList<MailSnooze>> GetAllAsync();

    /// <summary>The newest mail of the snoozed conversation outside Sent, Drafts, Deleted and Junk; null when none is left.</summary>
    Task<Guid?> GetRepresentativeMailIdAsync(MailSnooze snooze);

    /// <summary>Every row of the given accounts, active and due.</summary>
    Task<IReadOnlyList<MailSnooze>> GetAsync(IEnumerable<Guid> accountIds);

    /// <summary>Snoozes the conversations of <paramref name="mails"/>; a conversation already snoozed gets the new time.</summary>
    Task<IReadOnlyList<MailSnooze>> SnoozeAsync(IEnumerable<MailCopy> mails, DateTime untilUtc);

    /// <summary>Restores rows exactly as they were, for an undo.</summary>
    Task RestoreAsync(IReadOnlyList<MailSnooze> rows);

    /// <summary>Removes the snooze of the conversations of <paramref name="mails"/>.</summary>
    Task<IReadOnlyList<MailSnooze>> UnsnoozeAsync(IEnumerable<MailCopy> mails, Messaging.UI.MailSnoozeChangeReason reason);

    /// <summary>Removes the due rows of the accounts, so their conversations leave the Back from snooze group.</summary>
    Task<IReadOnlyList<MailSnooze>> ClearDueAsync(IEnumerable<Guid> accountIds);

    /// <summary>Ends the snooze of a conversation that received a new mail.</summary>
    Task EndForThreadAsync(Guid accountId, string threadId);

    /// <summary>
    /// Brings a conversation back in the Back from snooze group because a sent message in it got no reply. A
    /// conversation that already has a row keeps it. Reports the Woke change for a new row.
    /// </summary>
    Task<MailSnooze?> WakeForFollowUpAsync(Guid accountId, string? threadId, string? mailCopyId);

    /// <summary>Deletes rows whose conversation has no mail left outside Deleted and Junk.</summary>
    Task RemoveOrphansAsync();
}
