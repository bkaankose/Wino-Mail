using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;

namespace Wino.Core.Domain.Interfaces;

public interface INotificationBuilder
{
    /// <summary>
    /// Creates toast notifications for new mails.
    /// </summary>
    Task CreateNotificationsAsync(IEnumerable<MailCopy> newMailItems);

    /// <summary>
    /// Creates toast notifications for the specified mails without applying
    /// account notification preferences. Intended for manual UI testing.
    /// </summary>
    Task CreateTestNotificationsAsync(IEnumerable<MailCopy> mailItems);

    /// <summary>
    /// Gets the unread Inbox messages for each account and updates the taskbar icon.
    /// </summary>
    /// <returns></returns>
    Task UpdateTaskbarIconBadgeAsync();

    /// <summary>
    /// Rebuilds the taskbar jump list entries for accounts and folders that opt in.
    /// </summary>
    Task UpdateJumpListOptionsAsync();

    /// <summary>
    /// Adds to the calendar app-entry badge count for newly downloaded events.
    /// </summary>
    Task AddCalendarTaskbarBadgeCountAsync(int newlyDownloadedCount);

    /// <summary>
    /// Clears the calendar app-entry badge.
    /// </summary>
    Task ClearCalendarTaskbarBadgeAsync();

    /// <summary>
    /// Removes the toast notification for a specific mail by unique id.
    /// </summary>
    void RemoveNotification(Guid mailUniqueId);

    /// <summary>
    /// Shows a notification that the account requires attention.
    /// </summary>
    /// <param name="account">Account that needs attention.</param>
    void CreateAttentionRequiredNotification(MailAccount account);

    /// <summary>
    /// Shows a notification when the component that shows message content is unavailable.
    /// </summary>
    void CreateReaderRuntimeMissingNotification();

    /// <summary>
    /// Creates a calendar reminder toast for the specified calendar item.
    /// </summary>
    Task CreateCalendarReminderNotificationAsync(CalendarItem calendarItem, long reminderDurationInSeconds);

    /// <summary>
    /// Creates a calendar reminder without applying reminder scheduling rules. Intended for manual UI testing.
    /// </summary>
    Task CreateTestCalendarReminderNotificationAsync(CalendarItem calendarItem);

    /// <summary>
    /// Creates a People notification for the specified contact. Intended for manual UI testing.
    /// </summary>
    Task CreateTestPeopleNotificationAsync(AccountContact contact);

    /// <summary>
    /// Creates a To Do reminder for the specified task. Intended for manual UI testing.
    /// </summary>
    Task CreateTestTaskReminderNotificationAsync(AccountTask task);

    /// <summary>Shows the reminder of a task that fell due. Platforms that do not deliver task reminders yet keep the default no-op.</summary>
    Task CreateTaskReminderNotificationAsync(AccountTask task) => Task.CompletedTask;

    /// <summary>
    /// Shows that a WinoRelay test push reached this device. Platforms without a push channel keep the default no-op.
    /// </summary>
    Task CreateLiveNotificationsTestNotificationAsync() => Task.CompletedTask;

    /// <summary>Shows that nobody replied to a sent message by its reminder time. Platforms without it keep the default no-op.</summary>
    Task CreateMailFollowUpNotificationAsync(Guid mailUniqueId, string tag) => Task.CompletedTask;
}

