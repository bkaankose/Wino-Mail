#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graph.Me.Calendar.GetSchedule;
using Microsoft.Graph.Models;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar.Scheduling;

namespace Wino.Providers.Outlook.Synchronizers;

/// <summary>
/// Free and busy times through Graph calendar/getSchedule, which the calendar permissions already cover. Graph has it
/// for work and school accounts only.
/// </summary>
public partial class OutlookSynchronizer : IProviderAvailabilitySynchronizer
{
    // Graph refuses a getSchedule request with more schedules than this.
    private const int ScheduleBatchSize = 20;
    private const int ScheduleViewIntervalMinutes = 60;

    private readonly IMicrosoftAccountKindProvider? _accountKindProvider;

    public async Task<IReadOnlyList<PersonAvailability>> GetAvailabilityAsync(
        IReadOnlyList<string> addresses,
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken cancellationToken = default)
    {
        if (_accountKindProvider != null && await _accountKindProvider.IsPersonalAccountAsync(Account, cancellationToken).ConfigureAwait(false))
            return [.. addresses.Select(PersonAvailability.NotAvailable)];

        var people = new List<PersonAvailability>();

        foreach (var batch in addresses.Chunk(ScheduleBatchSize))
        {
            var response = await _graphClient.Me.Calendar.GetSchedule
                .PostAsGetSchedulePostResponseAsync(new GetSchedulePostRequestBody
                {
                    Schedules = [.. batch],
                    StartTime = ToGraphUtc(start),
                    EndTime = ToGraphUtc(end),
                    AvailabilityViewInterval = ScheduleViewIntervalMinutes
                }, cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            foreach (var schedule in response?.Value ?? [])
            {
                if (!string.IsNullOrWhiteSpace(schedule.ScheduleId))
                    people.Add(ToPersonAvailability(schedule.ScheduleId, schedule));
            }
        }

        return people;
    }

    public async Task<IReadOnlyDictionary<string, string>> GetSharedCalendarOwnersAsync(CancellationToken cancellationToken = default)
    {
        var owners = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var response = await _graphClient.Me.Calendars
            .GetAsync(configuration => configuration.QueryParameters.Select = ["id", "owner", "isDefaultCalendar"], cancellationToken)
            .ConfigureAwait(false);

        var calendars = response?.Value ?? [];

        // The mailbox address can differ from the sign-in address, so the default calendar says who the user is.
        var ownAddress = calendars.FirstOrDefault(calendar => calendar.IsDefaultCalendar == true)?.Owner?.Address ?? Account.Address;

        foreach (var calendar in calendars)
        {
            var owner = calendar.Owner?.Address;

            if (calendar.Id == null
                || string.IsNullOrWhiteSpace(owner)
                || string.Equals(owner, ownAddress, StringComparison.OrdinalIgnoreCase)
                || string.Equals(owner, Account.Address, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            owners[calendar.Id] = owner;
        }

        return owners;
    }

    private PersonAvailability ToPersonAvailability(string address, ScheduleInformation schedule)
    {
        if (schedule.Error != null || schedule.ScheduleItems == null)
            return PersonAvailability.NotAvailable(address);

        var periods = new List<CalendarBusyPeriod>();
        foreach (var item in schedule.ScheduleItems)
        {
            if (FromGraphDateTime(item.Start) is not { } itemStart || FromGraphDateTime(item.End) is not { } itemEnd)
                continue;

            periods.Add(new CalendarBusyPeriod(itemStart, itemEnd, item.Status switch
            {
                FreeBusyStatus.Free => CalendarItemShowAs.Free,
                FreeBusyStatus.Tentative => CalendarItemShowAs.Tentative,
                FreeBusyStatus.Oof => CalendarItemShowAs.OutOfOffice,
                FreeBusyStatus.WorkingElsewhere => CalendarItemShowAs.WorkingElsewhere,
                _ => CalendarItemShowAs.Busy
            }));
        }

        return new PersonAvailability { Address = address, IsKnown = true, BusyPeriods = periods };
    }
}
