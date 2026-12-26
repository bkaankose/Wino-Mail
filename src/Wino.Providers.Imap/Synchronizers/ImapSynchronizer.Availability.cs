#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar.Scheduling;

namespace Wino.Providers.Imap.Synchronizers;

/// <summary>The calendar server of an IMAP account is its CalDAV server.</summary>
public partial class ImapSynchronizer : IProviderAvailabilitySynchronizer
{
    public Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
        => _calDavSynchronizationEngine.GetAvailabilityAsync(Account, addresses, start, end, cancellationToken);

    public Task<IReadOnlyDictionary<string, string>> GetSharedCalendarOwnersAsync(CancellationToken cancellationToken = default)
        => _calDavSynchronizationEngine.GetSharedCalendarOwnersAsync(Account, cancellationToken);
}
