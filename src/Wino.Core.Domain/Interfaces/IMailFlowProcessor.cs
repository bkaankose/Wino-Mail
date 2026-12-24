#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Sends the mail of accounts set up for Wino Intelligence through the mail flow, one mail per request and each mail once:
/// new mail first, then the older mail from the setup's start date, oldest to newest. Labels, priority, the reader's note
/// and the briefing items all come from that one result.
/// </summary>
public interface IMailFlowProcessor
{
    /// <summary>The account's setup was saved, changed or removed: queues its older mail or drops its queue.</summary>
    Task SetupChangedAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>Puts one mail of a set-up account in front of the queue; false when the account is not set up.</summary>
    Task<bool> RequestAsync(Guid accountId, Guid mailUniqueId, CancellationToken cancellationToken = default);

    /// <summary>The older mail of the account that was queued from the start date, and how much of it is done.</summary>
    MailFlowBackfillProgress GetBackfillProgress(Guid accountId);
}

/// <param name="Total">Older mail queued from the start date; zero when nothing older is waiting.</param>
public readonly record struct MailFlowBackfillProgress(int Done, int Total)
{
    public bool IsReading => Total > 0 && Done < Total;
}
