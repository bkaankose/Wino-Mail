using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Itenso.TimePeriod;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Core.Domain.Interfaces;

public interface ICalendarService
{
    Task<List<AccountCalendar>> GetAccountCalendarsAsync(Guid accountId);
    Task<AccountCalendar> GetAccountCalendarAsync(Guid accountCalendarId);
    Task DeleteCalendarItemAsync(Guid calendarItemId);
    Task DeleteCalendarItemAsync(string calendarRemoteEventId, Guid calendarId);

    Task DeleteAccountCalendarAsync(AccountCalendar accountCalendar);

    /// <summary>
    /// Removes every calendar of the account together with its events, attendees, reminders,
    /// attachments and invitation mappings, and notifies the UI for each removed calendar and event.
    /// Used when the calendar mode is turned off for an account that keeps existing.
    /// </summary>
    /// <param name="keepAddedCalendars">
    /// Leaves the calendars the user added by hand. Set when only the source of the account's own calendars changes.
    /// </param>
    Task DeleteAccountCalendarDataAsync(Guid accountId, bool keepAddedCalendars = false);

    /// <summary>Stores a calendar the user added together with all its events, or nothing when that fails.</summary>
    Task InsertAddedCalendarAsync(AccountCalendar accountCalendar, AddedCalendarSource source, IReadOnlyList<CalendarItemRow> events);

    /// <summary>
    /// Stores the changes in one transaction, then notifies once per event, or once per series for its occurrences.
    /// </summary>
    Task ApplyCalendarItemChangesAsync(CalendarItemChangeSet changes);

    Task<List<AddedCalendarSource>> GetAddedCalendarSourcesAsync();
    Task<AddedCalendarSource> GetAddedCalendarSourceAsync(Guid accountCalendarId);

    /// <summary>Every stored event of the calendar, series masters and hidden rows included.</summary>
    Task<List<CalendarItem>> GetStoredCalendarItemsAsync(Guid accountCalendarId);
    Task InsertAccountCalendarAsync(AccountCalendar accountCalendar);
    Task UpdateAccountCalendarAsync(AccountCalendar accountCalendar);
    /// <summary>Colors of the calendars of accounts whose id sorts before <paramref name="accountId"/>.</summary>
    Task<List<string>> GetPrecedingAccountsCalendarColorsAsync(Guid accountId);
    Task SetPrimaryCalendarAsync(Guid accountId, Guid accountCalendarId);
    Task CreateNewCalendarItemAsync(CalendarItem calendarItem, List<CalendarEventAttendee> attendees);

    /// <summary>
    /// Retrieves calendar events for a given calendar within the specified time period.
    /// </summary>
    /// <param name="calendar">The calendar to retrieve events from.</param>
    /// <param name="period">The time period to query events for.</param>
    /// <returns>List of calendar items that fall within the requested period.</returns>
    Task<List<CalendarItem>> GetCalendarEventsAsync(IAccountCalendar calendar, ITimePeriod period);

    Task<CalendarItem> GetCalendarItemAsync(Guid accountCalendarId, string remoteEventId);

    /// <summary>
    /// Returns every occurrence row linked to the given series master.
    /// </summary>
    Task<List<CalendarItem>> GetRecurringChildrenAsync(Guid parentCalendarItemId);

    /// <summary>
    /// The series masters stored for a calendar: rows that carry a recurrence rule and have no parent. Masters sit
    /// outside any date-range query, so a provider that expands series itself uses this to reconcile deleted series.
    /// </summary>
    Task<List<CalendarItem>> GetRecurringMastersAsync(Guid accountCalendarId);
    Task UpdateCalendarDeltaSynchronizationToken(Guid calendarId, string deltaToken);

    /// <summary>
    /// Returns the correct calendar item based on the target details.
    /// </summary>
    /// <param name="targetDetails">Target details.</param>
    Task<CalendarItem> GetCalendarItemTargetAsync(CalendarItemTarget targetDetails);
    Task<CalendarItem> GetCalendarItemAsync(Guid id);

    /// <summary>
    /// Finds an event of an account by its link key: the provider event id (stored with or without the client
    /// tracking suffix) or the item id.
    /// </summary>
    Task<CalendarItem> GetCalendarItemByLinkKeyAsync(Guid accountId, string linkKey);
    Task<List<CalendarEventAttendee>> GetAttendeesAsync(Guid calendarEventTrackingId);
    Task<List<CalendarEventAttendee>> ManageEventAttendeesAsync(Guid calendarItemId, List<CalendarEventAttendee> allAttendees);
    Task UpdateCalendarItemAsync(CalendarItem calendarItem, List<CalendarEventAttendee> attendees);
    Task<List<CalendarItem>> SearchCalendarItemsAsync(string searchQuery, int limit, CancellationToken cancellationToken = default);

    /// <summary>The titles and locations of past events that a new event can be filled from.</summary>
    Task<CalendarEventSuggestionIndex> LoadEventSuggestionIndexAsync(CancellationToken cancellationToken = default);
    Task<List<Reminder>> GetRemindersAsync(Guid calendarItemId);
    Task SaveRemindersAsync(Guid calendarItemId, List<Reminder> reminders);
    Task SnoozeCalendarItemAsync(Guid calendarItemId, DateTime snoozedUntilLocal);

    /// <summary>
    /// Checks due reminder windows and returns reminder notifications that should trigger now.
    /// </summary>
    Task<List<CalendarReminderNotificationRequest>> CheckAndNotifyAsync(DateTime lastCheckLocal, DateTime nowLocal, ISet<string> sentReminderKeys, CancellationToken cancellationToken = default);

    /// <summary>
    /// The earliest local time after <paramref name="afterLocal"/> at which <see cref="CheckAndNotifyAsync"/> would report
    /// a reminder (snoozes included), or null when none is ahead. Mobile heads schedule a system wake-up for it while
    /// the reminder poller is not running.
    /// </summary>
    Task<DateTime?> GetNextReminderTriggerAsync(DateTime afterLocal, CancellationToken cancellationToken = default);

    /// <summary>
    /// The notification reminders that fire after <paramref name="fromLocal"/> and up to <paramref name="untilLocal"/>,
    /// earliest first and at most <paramref name="maximum"/>, with the same triggers <see cref="CheckAndNotifyAsync"/>
    /// reports. A head hands them to the operating system so they fire while the app is closed.
    /// </summary>
    Task<List<CalendarReminderNotificationRequest>> GetUpcomingReminderTriggersAsync(DateTime fromLocal, DateTime untilLocal, int maximum, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets predefined reminder options in minutes (1 Hour, 30 Min, 15 Min, 5 Min, 1 Min).
    /// </summary>
    int[] GetPredefinedReminderMinutes();

    #region Attachments

    /// <summary>
    /// Gets all attachments for a calendar event.
    /// </summary>
    Task<List<CalendarAttachment>> GetAttachmentsAsync(Guid calendarItemId);

    /// <summary>
    /// Inserts or updates calendar attachments.
    /// </summary>
    Task InsertOrReplaceAttachmentsAsync(List<CalendarAttachment> attachments);

    /// <summary>
    /// Marks an attachment as downloaded and updates its local file path.
    /// </summary>
    Task MarkAttachmentDownloadedAsync(Guid attachmentId, string localFilePath);

    /// <summary>
    /// Deletes all attachments for a calendar item.
    /// </summary>
    Task DeleteAttachmentsAsync(Guid calendarItemId);

    #endregion
}
