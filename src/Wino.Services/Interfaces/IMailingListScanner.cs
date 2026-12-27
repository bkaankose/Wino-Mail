#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Services.Interfaces;

/// <summary>Finds the senders the user can unsubscribe from in the mail that is stored on this device.</summary>
public interface IMailingListScanner
{
    /// <summary>Null before the first finished scan.</summary>
    DateTime? LastScanUtc { get; }

    /// <summary>
    /// Reads the stored mail of every account and replaces the lists the user receives. Mail in Junk, Sent, Drafts and
    /// shared mailboxes is left out. A cancelled scan changes nothing.
    /// </summary>
    /// <param name="progress">Receives whole percents.</param>
    Task ScanAsync(IProgress<int>? progress = null, CancellationToken cancellationToken = default);
}
