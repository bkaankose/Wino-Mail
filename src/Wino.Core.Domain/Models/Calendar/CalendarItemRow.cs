#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Calendar;

namespace Wino.Core.Domain.Models.Calendar;

/// <summary>An event with the rows stored next to it.</summary>
public sealed record CalendarItemRow(CalendarItem Item, List<CalendarEventAttendee> Attendees, List<Reminder> Reminders);

/// <summary>Changes to the events of one calendar that are stored together or not at all.</summary>
public sealed class CalendarItemChangeSet
{
    public List<CalendarItemRow> Added { get; } = [];
    public List<CalendarItemRow> Updated { get; } = [];
    public List<CalendarItem> Deleted { get; } = [];

    /// <summary>Stored in the same transaction when set.</summary>
    public AddedCalendarSource? Source { get; set; }

    public bool HasEventChanges => Added.Count > 0 || Updated.Count > 0 || Deleted.Count > 0;
}
