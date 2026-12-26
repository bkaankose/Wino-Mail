#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Calendar.Scheduling;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Free and busy times of other people, read from the account's server on every call. Nothing is written to the
/// database. Failures and slow servers give "not known"; only cancellation throws.
/// </summary>
public interface ICalendarAvailabilityService
{
    /// <summary>Returns one entry for every address, in the order of <paramref name="addresses"/>.</summary>
    Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        MailAccount account,
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default);

    /// <summary>The synchronized calendars of the account that belong to other people.</summary>
    Task<IReadOnlyList<SharedCalendarInfo>> GetSharedCalendarsAsync(MailAccount account, CancellationToken cancellationToken = default);
}
