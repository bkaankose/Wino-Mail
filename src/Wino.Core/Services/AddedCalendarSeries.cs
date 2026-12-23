#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Services;

namespace Wino.Core.Services;

/// <summary>
/// Keeps the stored occurrences of a series in an added calendar equal to its rule. The calendar shows stored
/// occurrences only, and no server sends them for these calendars.
/// </summary>
internal sealed class AddedCalendarSeries(ICalendarService calendarService)
{
    /// <summary>Call after the series was stored. <paramref name="previous"/> is the row it replaced, or null for a new event.</summary>
    public async Task UpdateOccurrencesAsync(CalendarItem? previous, CalendarItem current)
    {
        var source = await calendarService.GetAddedCalendarSourceAsync(current.CalendarId).ConfigureAwait(false);
        if (source == null || current.RecurringCalendarItemId != null)
            return;

        var before = previous == null ? [] : Expand(previous, source.ExpandedUntilUtc);
        var after = Expand(current, source.ExpandedUntilUtc);
        if (before.Count == 0 && after.Count == 0)
            return;

        var stored = previous == null
            ? []
            : await calendarService.GetRecurringChildrenAsync(current.Id).ConfigureAwait(false) ?? [];

        var attendees = await calendarService.GetAttendeesAsync(current.Id).ConfigureAwait(false) ?? [];
        var reminders = await calendarService.GetRemindersAsync(current.Id).ConfigureAwait(false) ?? [];
        var changes = new CalendarItemChangeSet();
        var storedIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in stored)
        {
            storedIds.Add(item.RemoteEventId);

            if (!after.TryGetValue(item.RemoteEventId, out var updated))
            {
                changes.Deleted.Add(item);
                continue;
            }

            // An occurrence that no longer matches its series was changed by itself and keeps its own values.
            if (before.TryGetValue(item.RemoteEventId, out var expected) && CalDavEventMapper.HasSameContent(item, expected))
            {
                updated.Id = item.Id;
                updated.CreatedAt = item.CreatedAt;
                changes.Updated.Add(CreateRow(updated, attendees, reminders));
            }
        }

        // An occurrence the old rule had and the calendar does not was deleted by the user.
        foreach (var (remoteId, item) in after)
        {
            if (!storedIds.Contains(remoteId) && !before.ContainsKey(remoteId))
                changes.Added.Add(CreateRow(item, attendees, reminders));
        }

        if (changes.HasEventChanges)
            await calendarService.ApplyCalendarItemChangesAsync(changes).ConfigureAwait(false);
    }

    /// <summary>A stored occurrence with its own copies of the attendees and reminders of its series.</summary>
    public static CalendarItemRow CreateRow(CalendarItem occurrence, IEnumerable<CalendarEventAttendee> attendees, IEnumerable<Reminder> reminders)
    {
        if (occurrence.Id == Guid.Empty)
            occurrence.Id = Guid.NewGuid();

        return new CalendarItemRow(
            occurrence,
            attendees.Select(attendee => new CalendarEventAttendee
            {
                Id = Guid.NewGuid(),
                CalendarItemId = occurrence.Id,
                Name = attendee.Name,
                Email = attendee.Email,
                Comment = attendee.Comment,
                AttendenceStatus = attendee.AttendenceStatus,
                IsOrganizer = attendee.IsOrganizer,
                IsOptionalAttendee = attendee.IsOptionalAttendee
            }).ToList(),
            reminders.Select(reminder => new Reminder
            {
                Id = Guid.NewGuid(),
                CalendarItemId = occurrence.Id,
                DurationInSeconds = reminder.DurationInSeconds,
                ReminderType = reminder.ReminderType
            }).ToList());
    }

    private static Dictionary<string, CalendarItem> Expand(CalendarItem master, DateTime untilUtc)
        => CalendarFileReader.ExpandSeries(master, DateTime.MinValue, untilUtc)
            .DistinctBy(item => item.RemoteEventId)
            .ToDictionary(item => item.RemoteEventId, StringComparer.Ordinal);
}
