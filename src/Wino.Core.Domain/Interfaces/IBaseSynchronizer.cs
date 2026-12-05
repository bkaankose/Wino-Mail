using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.SharedMailboxes;

namespace Wino.Core.Domain.Interfaces;

public interface IBaseSynchronizer
{
    /// <summary>
    /// Account that is assigned for this synchronizer.
    /// </summary>
    MailAccount Account { get; }

    /// <summary>
    /// Synchronizer state.
    /// </summary>
    AccountSynchronizerState State { get; }

    /// <summary>
    /// Queues a single request to be executed in the next synchronization.
    /// </summary>
    /// <param name="request">Request to queue.</param>
    void QueueRequest(IRequestBase request);

    /// <summary>
    /// Returns whether the synchronizer currently has requests waiting to execute.
    /// </summary>
    bool HasQueuedRequests();

    /// <summary>
    /// Returns whether a request matching <paramref name="predicate"/> is waiting to execute.
    /// </summary>
    bool HasQueuedRequests(Func<IRequestBase, bool> predicate);

    /// <summary>
    /// Returns a copy of the requests waiting to execute, in queue order. The queue is unchanged.
    /// </summary>
    IReadOnlyList<IRequestBase> GetQueuedRequestSnapshot();

    /// <summary>
    /// Removes and returns every request waiting to execute, in queue order, so a replacement
    /// synchronizer for the same account can queue them again instead of losing the user's actions.
    /// </summary>
    IReadOnlyList<IRequestBase> TakeQueuedRequests();

    /// <summary>
    /// Returns whether there is an in-progress (queued or currently executing) operation for the given mail unique id.
    /// </summary>
    /// <param name="mailUniqueId">Mail unique id to check.</param>
    bool HasPendingOperation(Guid mailUniqueId);

    /// <summary>
    /// Returns mail unique ids that currently have queued or executing operations.
    /// </summary>
    IReadOnlyCollection<Guid> GetPendingOperationUniqueIds();

    /// <summary>
    /// Returns whether there is an in-progress (queued or currently executing) operation for the given calendar item id.
    /// </summary>
    /// <param name="calendarItemId">Calendar item id to check.</param>
    bool HasPendingCalendarOperation(Guid calendarItemId);

    /// <summary>
    /// Returns calendar item ids that currently have queued or executing operations.
    /// </summary>
    IReadOnlyCollection<Guid> GetPendingCalendarOperationIds();

    /// <summary>
    /// Returns the wanted state of events whose edit is queued or executing. The database keeps the previous state
    /// until the server accepts the edit, so a view that reloads from storage shows these instead.
    /// </summary>
    IReadOnlyCollection<CalendarItem> GetPendingCalendarEdits();

    bool HasPendingContactOperation(Guid contactId);

    IReadOnlyCollection<Guid> GetPendingContactOperationIds();

    /// <summary>
    /// Synchronizes profile information with the server.
    /// Sender name and Profile picture are updated.
    /// </summary>
    /// <returns>Profile information model that holds the values.</returns>
    Task<ProfileInformation> GetProfileInformationAsync();

    /// <summary>
    /// Asks the server whether the signed-in user can open the mailbox at <paramref name="address"/>, and where its
    /// folders start. Changes nothing. Providers without shared mailboxes answer <see cref="SharedMailboxProbeStatus.NotSupported"/>.
    /// </summary>
    Task<SharedMailboxProbeResult> ProbeSharedMailboxAsync(string address, CancellationToken cancellationToken);
}
