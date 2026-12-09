using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.MimeBackfill;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Downloads the MIME of synchronized mail in the background, one message at a time, after each account's initial
/// synchronization. Only heads with <see cref="IPlatformCapabilities.LocalSearch"/> run it, and only while
/// <see cref="IPreferencesService.IsFullContentSearchEnabled"/> is on.
/// </summary>
public interface IMimeBackfillService
{
    MimeBackfillStatus Status { get; }

    /// <summary>The background loop over every account; ends when the token is cancelled.</summary>
    Task RunAsync(CancellationToken cancellationToken);

    /// <summary>
    /// One pass over the account's waiting mail without the start delay, the search switch or the other accounts.
    /// Returns how many messages it downloaded. The provider's rate and back-off still apply.
    /// </summary>
    Task<int> RunAccountAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>The user removed downloaded mail of the account; mail older than <paramref name="olderThanUtc"/> is never downloaded again.</summary>
    Task NoteUserDeletionAsync(Guid accountId, DateTime olderThanUtc);
}
