#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Exchange.WebServices.Data;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar.Scheduling;

namespace Wino.Providers.Exchange.Synchronizers.Exchange;

// Free and busy times over EWS (MS-OXWAVLS GetUserAvailability 3.1.4.1). MAPI accounts use the same EWS endpoint, as
// for automatic replies; ActiveSync accounts have none.
public partial class ExchangeSynchronizer : IProviderAvailabilitySynchronizer
{
    // The server refuses a request for more mailboxes than this (MS-OXWAVLS MailboxDataArray).
    private const int AvailabilityBatchSize = 100;

    public async Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        var service = await CreateServiceAsync(cancellationToken, TimeZoneInfo.Utc).ConfigureAwait(false);

        // The time window is whole days; in the UTC service these are UTC days.
        var window = new TimeWindow(start.UtcDateTime.Date, end.UtcDateTime.Date.AddDays(1));
        var options = new AvailabilityOptions { RequestedFreeBusyView = FreeBusyViewType.FreeBusy };
        var people = new List<PersonAvailability>();

        foreach (var batch in addresses.Chunk(AvailabilityBatchSize))
        {
            var results = await service
                .GetUserAvailability(batch.Select(address => new AttendeeInfo(address)), window, AvailabilityData.FreeBusy, options, cancellationToken)
                .ConfigureAwait(false);

            var responses = results.AttendeesAvailability.ToList();

            for (var i = 0; i < batch.Length; i++)
            {
                people.Add(i < responses.Count
                    ? ToPersonAvailability(batch[i], responses[i])
                    : PersonAvailability.NotAvailable(batch[i]));
            }
        }

        return people;
    }

    // Wino synchronizes only the calendars of the user's own mailbox from Exchange.
    public System.Threading.Tasks.Task<IReadOnlyDictionary<string, string>> GetSharedCalendarOwnersAsync(CancellationToken cancellationToken = default)
        => System.Threading.Tasks.Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

    private static PersonAvailability ToPersonAvailability(string address, AttendeeAvailability availability)
    {
        // Without rights the server answers with the view type None, or with merged data only, and no events.
        if (availability.Result == ServiceResult.Error || availability.ViewType is FreeBusyViewType.None or FreeBusyViewType.MergedOnly)
            return PersonAvailability.NotAvailable(address);

        var periods = new List<CalendarBusyPeriod>();
        foreach (var calendarEvent in availability.CalendarEvents)
        {
            if (ToUtc(calendarEvent.StartTime) is not { } eventStart || ToUtc(calendarEvent.EndTime) is not { } eventEnd)
                continue;

            periods.Add(new CalendarBusyPeriod(eventStart, eventEnd, calendarEvent.FreeBusyStatus switch
            {
                LegacyFreeBusyStatus.Free => CalendarItemShowAs.Free,
                LegacyFreeBusyStatus.Tentative => CalendarItemShowAs.Tentative,
                LegacyFreeBusyStatus.OOF => CalendarItemShowAs.OutOfOffice,
                LegacyFreeBusyStatus.WorkingElsewhere => CalendarItemShowAs.WorkingElsewhere,
                _ => CalendarItemShowAs.Busy
            }));
        }

        return new PersonAvailability { Address = address, IsKnown = true, BusyPeriods = periods };
    }
}
