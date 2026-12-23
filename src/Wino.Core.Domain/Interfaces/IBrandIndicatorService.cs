#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// BIMI brand logos (Brand Indicators for Message Identification). A logo is given only for one message that passed
/// DMARC for its From domain, and only when that domain enforces DMARC and publishes a valid logo. Never throws.
/// </summary>
public interface IBrandIndicatorService
{
    /// <summary>
    /// The absolute path of the PNG of the sender's logo for this message; null when the message has none, sender
    /// pictures are off, or the check cannot run (no MIME on the device, no network).
    /// </summary>
    Task<string?> GetLogoPathAsync(Guid accountId, Guid fileId, string? fromAddress, CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether this message passed DMARC for its From domain (the provider's trusted Authentication-Results, else an aligned
    /// DKIM signature checked on the device). False when it did not or the check cannot run. Never throws.
    /// </summary>
    Task<bool> IsSenderAuthenticatedAsync(Guid accountId, Guid fileId, string? fromAddress, CancellationToken cancellationToken = default);

    /// <summary>Forgets every domain answer and message verdict and deletes the logo files.</summary>
    Task ClearCacheAsync();
}
