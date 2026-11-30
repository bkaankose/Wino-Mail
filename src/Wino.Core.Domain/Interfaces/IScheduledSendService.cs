#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Drafts Wino sends itself at a chosen time, for accounts whose server cannot schedule a message. This local queue
/// is an owner-approved exception to "no offline queue": there are no retries, and a failed send leaves the draft
/// with its row marked failed. Every change is reported as a ScheduledSendChanged message, and the service reports
/// the Due change itself when a time comes while the app runs.
/// </summary>
public interface IScheduledSendService
{
    /// <summary>Loads the rows once and arms the timer. Safe to call again.</summary>
    Task InitializeAsync();

    /// <summary>The row of the draft, from memory; null when it is not scheduled. Valid after <see cref="InitializeAsync"/>.</summary>
    ScheduledSend? Find(Guid mailUniqueId);

    /// <summary>The rows of the account whose time has come and that have not failed.</summary>
    Task<IReadOnlyList<ScheduledSend>> GetDueAsync(Guid accountId);

    /// <summary>Schedules the draft; an existing row gets the new time and loses its failure.</summary>
    Task<ScheduledSend> ScheduleAsync(MailCopy draft, DateTime sendAtUtc);

    /// <summary>Removes the schedule of the draft, if there is one.</summary>
    Task CancelAsync(Guid mailUniqueId);

    /// <summary>Removes a row whose draft was sent.</summary>
    Task CompleteAsync(Guid id);

    /// <summary>Keeps the row and marks it failed with the error.</summary>
    Task MarkFailedAsync(Guid id, string error);

    /// <summary>Deletes rows whose draft no longer exists.</summary>
    Task RemoveOrphansAsync();
}
