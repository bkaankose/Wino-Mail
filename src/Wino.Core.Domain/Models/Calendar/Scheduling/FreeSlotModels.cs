#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Calendar.Scheduling;

/// <summary>A person or shared calendar whose time counts. People without availability are not listed.</summary>
public sealed class SchedulingParticipant
{
    public required string Key { get; init; }
    public bool IsRequired { get; init; } = true;
    public List<CalendarBusyPeriod> BusyPeriods { get; init; } = [];

    public bool IsBusy(DateTimeOffset start, DateTimeOffset end)
    {
        foreach (var period in BusyPeriods)
        {
            if (period.Blocks && period.Overlaps(start, end))
                return true;
        }

        return false;
    }
}

public sealed class FreeSlotRequest
{
    /// <summary>The event's own start date in <see cref="EventTimeZone"/>. Earlier days are never suggested.</summary>
    public required DateOnly BaseDate { get; init; }

    /// <summary>The length of the event. For all-day events a whole number of days.</summary>
    public required TimeSpan Duration { get; init; }

    public bool IsAllDay { get; init; }
    public required DateTimeOffset Now { get; init; }
    public required TimeZoneInfo EventTimeZone { get; init; }

    /// <summary>The zone the working hours are in: the user's own.</summary>
    public required TimeZoneInfo WorkTimeZone { get; init; }

    public required WorkingHours WorkingHours { get; init; }
    public List<SchedulingParticipant> Participants { get; init; } = [];
    public int MaximumCount { get; init; } = 4;
    public int LookAheadDays { get; init; } = 14;
}

/// <summary>One suggested time. <see cref="BusyKeys"/> holds the keys of the participants who are busy then.</summary>
public sealed class FreeSlot
{
    public required DateTimeOffset Start { get; init; }
    public required DateTimeOffset End { get; init; }

    /// <summary>False when a required participant is busy, which happens only when no time is free for everyone.</summary>
    public bool IsFreeForRequired { get; init; }

    public List<string> BusyKeys { get; init; } = [];
}
