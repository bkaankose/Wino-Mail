#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Services;

/// <summary>Turns parsed iCalendar events into the rows Wino stores. Shared by CalDAV and added calendars.</summary>
public static class CalDavEventMapper
{
    /// <summary>Writes every value the iCalendar event carries to <paramref name="item"/>. Its id and series link stay.</summary>
    public static void Apply(CalendarItem item, CalDavCalendarEvent source, AccountCalendar calendar, MailAccount? organizerAccount)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(calendar);

        var startTimeZone = NormalizeTimeZoneId(source.StartTimeZone, source.Start, source.StartIsFloating);
        var endTimeZone = NormalizeTimeZoneId(source.EndTimeZone, source.End, source.EndIsFloating);
        if (string.IsNullOrWhiteSpace(endTimeZone))
            endTimeZone = startTimeZone;

        item.RemoteEventId = source.RemoteEventId;
        item.CalendarId = calendar.Id;
        item.StartDate = ConvertToEventWallClock(source.Start, startTimeZone);
        item.DurationInSeconds = Math.Max(0, (source.End - source.Start).TotalSeconds);
        item.StartTimeZone = startTimeZone;
        item.EndTimeZone = endTimeZone;
        item.Title = source.Title;
        item.Description = source.Description;
        item.Location = source.Location;
        item.Recurrence = source.Recurrence;
        item.Status = source.Status;
        item.Visibility = source.Visibility;
        item.ShowAs = source.ShowAs;
        item.IsHidden = source.IsHidden;
        item.HtmlLink = string.Empty;
        item.DirectJoinLink = CalendarJoinLinkResolver.ResolveDirectJoinLink(string.Empty, item.Description);
        item.IsLocked = false;
        item.OrganizerDisplayName = !string.IsNullOrWhiteSpace(source.OrganizerDisplayName)
            ? source.OrganizerDisplayName
            : organizerAccount?.SenderName ?? string.Empty;
        item.OrganizerEmail = !string.IsNullOrWhiteSpace(source.OrganizerEmail)
            ? source.OrganizerEmail
            : organizerAccount?.Address ?? string.Empty;
        item.AssignedCalendar = calendar;

        if (item.CreatedAt == default)
            item.CreatedAt = DateTimeOffset.UtcNow;

        item.UpdatedAt = DateTimeOffset.UtcNow;
    }

    public static List<CalendarEventAttendee> CreateAttendees(CalDavCalendarEvent source, Guid calendarItemId)
        => (source.Attendees ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Email))
            .Select(a => new CalendarEventAttendee
            {
                Id = Guid.NewGuid(),
                CalendarItemId = calendarItemId,
                Name = a.Name,
                Email = a.Email,
                AttendenceStatus = a.AttendenceStatus,
                IsOrganizer = a.IsOrganizer,
                IsOptionalAttendee = a.IsOptionalAttendee
            })
            .ToList();

    public static List<Reminder> CreateReminders(CalDavCalendarEvent source, Guid calendarItemId)
        => (source.Reminders ?? [])
            .Select(r => new Reminder
            {
                Id = Guid.NewGuid(),
                CalendarItemId = calendarItemId,
                DurationInSeconds = r.DurationInSeconds,
                ReminderType = r.ReminderType
            })
            .ToList();

    /// <summary>The two rows show the same event, whatever their ids and dates of change are.</summary>
    public static bool HasSameContent(CalendarItem left, CalendarItem right)
        => left.StartDate == right.StartDate
           && left.DurationInSeconds.Equals(right.DurationInSeconds)
           && IsSame(left.Title, right.Title)
           && IsSame(left.Description, right.Description)
           && IsSame(left.Location, right.Location)
           && IsSame(left.Recurrence, right.Recurrence)
           && IsSame(left.StartTimeZone, right.StartTimeZone)
           && IsSame(left.EndTimeZone, right.EndTimeZone)
           && left.ShowAs == right.ShowAs
           && left.Status == right.Status
           && left.Visibility == right.Visibility
           && left.IsHidden == right.IsHidden;

    private static bool IsSame(string? left, string? right)
        => string.Equals(left ?? string.Empty, right ?? string.Empty, StringComparison.Ordinal);

    private static string NormalizeTimeZoneId(string timeZoneId, DateTimeOffset value, bool isFloating)
    {
        if (isFloating)
            return string.Empty;

        if (!string.IsNullOrWhiteSpace(timeZoneId))
            return timeZoneId;

        if (value != default && value.Offset == TimeSpan.Zero)
            return TimeZoneInfo.Utc.Id;

        return string.Empty;
    }

    private static DateTime ConvertToEventWallClock(DateTimeOffset value, string eventTimeZoneId)
    {
        if (value == default)
            return default;

        if (string.IsNullOrWhiteSpace(eventTimeZoneId))
            return DateTime.SpecifyKind(value.DateTime, DateTimeKind.Unspecified);

        try
        {
            var eventTimeZone = TimeZoneInfo.FindSystemTimeZoneById(eventTimeZoneId);
            var inEventTimeZone = TimeZoneInfo.ConvertTime(value, eventTimeZone);
            return DateTime.SpecifyKind(inEventTimeZone.DateTime, DateTimeKind.Unspecified);
        }
        catch
        {
            return DateTime.SpecifyKind(value.DateTime, DateTimeKind.Unspecified);
        }
    }
}
