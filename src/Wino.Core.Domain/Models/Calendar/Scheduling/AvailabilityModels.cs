#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Calendar.Scheduling;

/// <summary>A time in which somebody has something in the calendar. The end is exclusive.</summary>
public sealed record CalendarBusyPeriod(DateTimeOffset Start, DateTimeOffset End, CalendarItemShowAs ShowAs)
{
    /// <summary>Free and working elsewhere do not stop a meeting.</summary>
    public bool Blocks => ShowAs is CalendarItemShowAs.Busy or CalendarItemShowAs.Tentative or CalendarItemShowAs.OutOfOffice;

    public bool Overlaps(DateTimeOffset start, DateTimeOffset end) => Start < end && End > start;
}

/// <summary>
/// What the server said about one address. <see cref="IsKnown"/> false means nobody could tell, which is not the same
/// as free.
/// </summary>
public sealed class PersonAvailability
{
    public required string Address { get; init; }
    public bool IsKnown { get; init; }
    public List<CalendarBusyPeriod> BusyPeriods { get; init; } = [];

    public static PersonAvailability NotAvailable(string address) => new() { Address = address };
}

/// <summary>
/// A calendar in the user's own list that belongs to somebody else. <see cref="OwnerAddress"/> is empty when the
/// provider does not tell whose it is.
/// </summary>
public sealed record SharedCalendarInfo(AccountCalendar Calendar, string OwnerAddress);
