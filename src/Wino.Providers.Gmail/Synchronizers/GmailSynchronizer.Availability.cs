#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar.Scheduling;
using Wino.Providers.Gmail.Google.Apis.Calendar.v3.Data;

namespace Wino.Providers.Gmail.Synchronizers;

/// <summary>Free and busy times through the Calendar API's freeBusy.query, which the calendar scope already covers.</summary>
public partial class GmailSynchronizer : IProviderAvailabilitySynchronizer
{
    // Google returns free/busy for at most this many calendars in one request.
    private const int FreeBusyBatchSize = 50;

    // Group, holiday, birthday and imported calendars; every other calendar id is the owner's mail address.
    private const string GoogleCalendarIdSuffix = "calendar.google.com";
    private const string GroupCalendarIdSuffix = "@group.calendar.google.com";

    public async Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        var people = new List<PersonAvailability>();

        foreach (var batch in addresses.Chunk(FreeBusyBatchSize))
        {
            var response = await _calendarService.FreeBusy
                .Query(new FreeBusyRequest
                {
                    TimeMin = start.ToUniversalTime(),
                    TimeMax = end.ToUniversalTime(),
                    Items = [.. batch.Select(address => new FreeBusyRequestItem { Id = address })]
                })
                .ExecuteAsync(cancellationToken)
                .ConfigureAwait(false);

            if (response?.Calendars == null)
                continue;

            foreach (var (address, calendar) in response.Calendars)
            {
                // notFound covers both an unknown address and a person who does not share availability with the user.
                people.Add(calendar == null || calendar.Errors is { Count: > 0 }
                    ? PersonAvailability.NotAvailable(address)
                    : new PersonAvailability
                    {
                        Address = address,
                        IsKnown = true,
                        BusyPeriods = [.. (calendar.Busy ?? []).Select(period => new CalendarBusyPeriod(period.Start, period.End, CalendarItemShowAs.Busy))]
                    });
            }
        }

        return people;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetSharedCalendarOwnersAsync(CancellationToken cancellationToken = default)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var calendars = await _gmailChangeProcessor.GetAccountCalendarsAsync(Account.Id).ConfigureAwait(false);

        foreach (var calendar in calendars)
        {
            var id = calendar.RemoteCalendarId ?? string.Empty;

            if (calendar.IsPrimary || string.Equals(id, Account.Address, StringComparison.OrdinalIgnoreCase))
                continue;

            if (id.EndsWith(GroupCalendarIdSuffix, StringComparison.OrdinalIgnoreCase))
            {
                if (calendar.IsReadOnly)
                    owners[id] = string.Empty;
            }
            else if (id.Contains('@') && !id.EndsWith(GoogleCalendarIdSuffix, StringComparison.OrdinalIgnoreCase))
            {
                owners[id] = id;
            }
        }

        return owners;
    }
}
