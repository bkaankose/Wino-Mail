#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Calendar.Scheduling;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Asks the calendar server of the account when other people are busy. Nothing is stored.</summary>
public interface IProviderAvailabilitySynchronizer
{
    /// <summary>
    /// Returns the busy periods of the addresses the server knows. An address it does not know, or may not tell about,
    /// is left out or returned as not known.
    /// </summary>
    Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The owners of the calendars that other people share with this account: remote calendar id to mail address, or to
    /// an empty string when the calendar is shared but the owner's address is unknown.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetSharedCalendarOwnersAsync(CancellationToken cancellationToken = default);
}
