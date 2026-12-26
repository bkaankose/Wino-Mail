#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Calendar.Scheduling;

namespace Wino.Core.Domain.Interfaces;

/// <summary>Free and busy times of other calendar users (RFC 6638 section 5).</summary>
public partial interface ICalDavClient
{
    /// <summary>
    /// Asks the scheduling outbox for the busy periods of the addresses. Every address the server answers for without
    /// success is returned as not known.
    /// </summary>
    /// <param name="organizerAddress">The user's own calendar address; servers refuse a request for somebody else.</param>
    Task<IReadOnlyList<PersonAvailability>> RequestFreeBusyAsync(
        CalDavConnectionSettings connectionSettings,
        string scheduleOutboxHref,
        string organizerAddress,
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default);

    /// <summary>The first mail address of a principal's calendar-user-address-set, or empty when it lists none.</summary>
    Task<string> GetPrincipalMailAddressAsync(
        CalDavConnectionSettings connectionSettings,
        string principalHref,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The calendars that another user shared into these homes, by remote calendar id, with the owner's principal or an
    /// empty text. Servers such as sabre/dav name the user as owner of the shared copy, so its owner property says nothing.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetSharedCalendarPrincipalsAsync(
        CalDavConnectionSettings connectionSettings,
        IReadOnlyList<string> calendarHomeHrefs,
        CancellationToken cancellationToken = default);
}
