using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Itenso.TimePeriod;
using Serilog;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Messaging.Client.Calendar;

namespace Wino.Services;

public partial class CalendarService : BaseDatabaseService, ICalendarService
{
    // Predefined reminder options in minutes
    private static readonly int[] PredefinedReminderMinutes = [60, 30, 15, 5, 1];

    private readonly IItemLinkService _itemLinks;

    public CalendarService(IDatabaseService databaseService, IMessenger messenger, IItemLinkService itemLinks = null) : base(databaseService, messenger)
    {
        _itemLinks = itemLinks;
    }

    public int[] GetPredefinedReminderMinutes() => PredefinedReminderMinutes;

    /// <summary>
    /// Loads the AssignedCalendar (and its MailAccount) for a CalendarItem if not already loaded.
    /// </summary>
    private async Task LoadAssignedCalendarAsync(CalendarItem calendarItem)
    {
        if (calendarItem == null || calendarItem.AssignedCalendar != null) return;

        calendarItem.AssignedCalendar = await Connection.GetAsync<AccountCalendar>(calendarItem.CalendarId);
        if (calendarItem.AssignedCalendar != null)
        {
            calendarItem.AssignedCalendar.MailAccount = await Connection.GetAsync<MailAccount>(calendarItem.AssignedCalendar.AccountId);
        }
    }

    public Task<List<AccountCalendar>> GetAccountCalendarsAsync(Guid accountId)
        => Connection.Table<AccountCalendar>()
            .Where(x => x.AccountId == accountId)
            .OrderByDescending(a => a.IsPrimary)
            // Callers take the first writable calendar as the default, which must be one of the account's own.
            .ThenBy(a => a.AddedKind)
            .ToListAsync();

    public async Task InsertAccountCalendarAsync(AccountCalendar accountCalendar)
    {
        await Connection.InsertAsync(accountCalendar, typeof(AccountCalendar));

        Messenger.Send(new CalendarListAdded(accountCalendar));
    }

    // Ordering by account id lets accounts that synchronize at the same time settle on distinct colors instead of
    // all moving away from each other.
    public Task<List<string>> GetPrecedingAccountsCalendarColorsAsync(Guid accountId)
        => Connection.QueryScalarsAsync<string>("SELECT BackgroundColorHex FROM AccountCalendar WHERE AccountId < ?", accountId);

    public async Task UpdateAccountCalendarAsync(AccountCalendar accountCalendar)
    {
        if (accountCalendar.IsPrimary)
        {
            await Connection.ExecuteAsync(
                "UPDATE AccountCalendar SET IsPrimary = 0 WHERE AccountId = ? AND Id != ?",
                accountCalendar.AccountId,
                accountCalendar.Id);
        }

        await Connection.UpdateAsync(accountCalendar, typeof(AccountCalendar));

        Messenger.Send(new CalendarListUpdated(accountCalendar));
    }

    public async Task SetPrimaryCalendarAsync(Guid accountId, Guid accountCalendarId)
    {
        await Connection.RunInTransactionAsync(connection =>
        {
            connection.Execute(
                "UPDATE AccountCalendar SET IsPrimary = 0 WHERE AccountId = ?",
                accountId);

            connection.Execute(
                "UPDATE AccountCalendar SET IsPrimary = 1 WHERE AccountId = ? AND Id = ?",
                accountId,
                accountCalendarId);
        });

        var calendars = await GetAccountCalendarsAsync(accountId).ConfigureAwait(false);

        foreach (var calendar in calendars)
        {
            Messenger.Send(new CalendarListUpdated(calendar));
        }
    }

    public async Task DeleteAccountCalendarAsync(AccountCalendar accountCalendar)
    {
        // CalendarItem has no AccountId column; the calendar id already scopes the rows to one account. The item rows
        // go last so the subqueries still find them.
        await Connection.RunInTransactionAsync(transaction =>
        {
            transaction.Execute("DELETE FROM CalendarEventAttendee WHERE CalendarItemId IN (SELECT Id FROM CalendarItem WHERE CalendarId = ?)", accountCalendar.Id);
            transaction.Execute("DELETE FROM Reminder WHERE CalendarItemId IN (SELECT Id FROM CalendarItem WHERE CalendarId = ?)", accountCalendar.Id);
            transaction.Execute("DELETE FROM CalendarAttachment WHERE CalendarItemId IN (SELECT Id FROM CalendarItem WHERE CalendarId = ?)", accountCalendar.Id);
            transaction.Execute("DELETE FROM CalendarItem WHERE CalendarId = ?", accountCalendar.Id);
            transaction.Execute("DELETE FROM AddedCalendarSource WHERE CalendarId = ?", accountCalendar.Id);
            transaction.Execute("DELETE FROM AccountCalendar WHERE Id = ?", accountCalendar.Id);
        }).ConfigureAwait(false);

        Messenger.Send(new CalendarListDeleted(accountCalendar));
    }

    public async Task DeleteAccountCalendarDataAsync(Guid accountId, bool keepAddedCalendars = false)
    {
        var accountCalendars = await Connection.Table<AccountCalendar>()
            .Where(calendar => calendar.AccountId == accountId)
            .ToListAsync()
            .ConfigureAwait(false);

        if (keepAddedCalendars)
            accountCalendars.RemoveAll(calendar => calendar.IsAdded);

        var deletedCalendarItems = new List<CalendarItem>();
        foreach (var accountCalendar in accountCalendars)
        {
            var calendarItems = await Connection.Table<CalendarItem>()
                .Where(item => item.CalendarId == accountCalendar.Id)
                .ToListAsync()
                .ConfigureAwait(false);

            deletedCalendarItems.AddRange(calendarItems);
        }

        await Connection.RunInTransactionAsync(transaction =>
        {
            foreach (var calendarItem in deletedCalendarItems)
            {
                transaction.Execute("DELETE FROM CalendarEventAttendee WHERE CalendarItemId = ?", calendarItem.Id);
                transaction.Execute("DELETE FROM Reminder WHERE CalendarItemId = ?", calendarItem.Id);
                transaction.Execute("DELETE FROM CalendarAttachment WHERE CalendarItemId = ?", calendarItem.Id);
            }

            foreach (var accountCalendar in accountCalendars)
            {
                transaction.Execute("DELETE FROM CalendarItem WHERE CalendarId = ?", accountCalendar.Id);
                transaction.Execute("DELETE FROM AddedCalendarSource WHERE CalendarId = ?", accountCalendar.Id);
                transaction.Execute("DELETE FROM AccountCalendar WHERE Id = ?", accountCalendar.Id);
            }

            transaction.Execute("DELETE FROM MailInvitationCalendarMapping WHERE AccountId = ?", accountId);
        }).ConfigureAwait(false);

        foreach (var calendarItem in deletedCalendarItems)
        {
            Messenger.Send(new CalendarItemDeleted(calendarItem, EntityUpdateSource.Server));
        }

        foreach (var accountCalendar in accountCalendars)
        {
            Messenger.Send(new CalendarListDeleted(accountCalendar));
        }
    }

    public async Task DeleteCalendarItemAsync(Guid calendarItemId)
    {
        var calendarItem = await Connection.GetAsync<CalendarItem>(calendarItemId);

        if (calendarItem == null) return;

        List<CalendarItem> eventsToRemove = new();

        // In case of parent event, delete all child events as well.
        // Children go first: a deleted parent makes the calendar reload, which must not find them anymore.
        if (!string.IsNullOrEmpty(calendarItem.Recurrence))
        {
            var recurringEvents = await Connection.Table<CalendarItem>().Where(a => a.RecurringCalendarItemId == calendarItemId).ToListAsync().ConfigureAwait(false);

            eventsToRemove.AddRange(recurringEvents);
        }

        eventsToRemove.Add(calendarItem);

        foreach (var @event in eventsToRemove)
        {
            await Connection.Table<CalendarItem>().DeleteAsync(x => x.Id == @event.Id).ConfigureAwait(false);
            await Connection.Table<CalendarEventAttendee>().DeleteAsync(a => a.CalendarItemId == @event.Id).ConfigureAwait(false);
            await Connection.Table<Reminder>().DeleteAsync(r => r.CalendarItemId == @event.Id).ConfigureAwait(false);
            await Connection.Table<CalendarAttachment>().DeleteAsync(a => a.CalendarItemId == @event.Id).ConfigureAwait(false);

            Messenger.Send(new CalendarItemDeleted(@event, EntityUpdateSource.Server));
        }
    }

    public async Task DeleteCalendarItemAsync(string calendarRemoteEventId, Guid calendarId)
    {
        var calendarItem = await FindCalendarItemByRemoteEventIdAsync(calendarId, calendarRemoteEventId).ConfigureAwait(false);

        if (calendarItem == null) return;

        await DeleteCalendarItemAsync(calendarItem.Id);
    }

    public async Task CreateNewCalendarItemAsync(CalendarItem calendarItem, List<CalendarEventAttendee> attendees)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(calendarItem.DirectJoinLink))
                calendarItem.DirectJoinLink = CalendarJoinLinkResolver.ResolveDirectJoinLink(null, calendarItem.Description);

            await Connection.RunInTransactionAsync((conn) =>
            {
                conn.Insert(calendarItem, typeof(CalendarItem));

                if (attendees != null)
                {
                    conn.InsertAll(attendees, typeof(CalendarEventAttendee));
                }
            });

            Messenger.Send(new CalendarItemAdded(calendarItem, EntityUpdateSource.Server));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error creating new calendar item");
            return;
        }

        await ConfirmPendingLinksAsync(calendarItem).ConfigureAwait(false);
    }

    // Rows are stored only after the server confirmed them, so a stored row ends the wait of links created with it.
    private Task ConfirmPendingLinksAsync(CalendarItem calendarItem)
        => _itemLinks is null || calendarItem is null
            ? Task.CompletedTask
            : _itemLinks.ConfirmPendingLinksAsync(calendarItem.Id, Wino.Core.Domain.Models.Links.ItemLinkKeys.ForEvent(calendarItem));

    public async Task UpdateCalendarItemAsync(CalendarItem calendarItem, List<CalendarEventAttendee> attendees)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(calendarItem.DirectJoinLink))
                calendarItem.DirectJoinLink = CalendarJoinLinkResolver.ResolveDirectJoinLink(null, calendarItem.Description);

            await Connection.RunInTransactionAsync((conn) =>
            {
                conn.Update(calendarItem, typeof(CalendarItem));

                // Clear existing attendees and add new ones
                conn.Table<CalendarEventAttendee>().Delete(a => a.CalendarItemId == calendarItem.Id);

                if (attendees != null)
                {
                    conn.InsertAll(attendees, typeof(CalendarEventAttendee));
                }
            });

            Messenger.Send(new CalendarItemUpdated(calendarItem, EntityUpdateSource.Server));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error updating calendar item");
            return;
        }

        await ConfirmPendingLinksAsync(calendarItem).ConfigureAwait(false);
    }

    public async Task<List<CalendarItem>> SearchCalendarItemsAsync(string searchQuery, int limit, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(searchQuery) || limit <= 0)
            return [];

        var pattern = $"%{searchQuery.Trim()}%";
        var results = await Connection.QueryAsync<CalendarItem>(
            """
            SELECT *
            FROM CalendarItem
            WHERE IsHidden = 0
              AND (Recurrence IS NULL OR Recurrence = '' OR RecurringCalendarItemId IS NOT NULL)
              AND (Title LIKE ? OR Description LIKE ? OR Location LIKE ?)
            ORDER BY StartDate DESC
            LIMIT ?
            """,
            pattern,
            pattern,
            pattern,
            limit).ConfigureAwait(false);

        foreach (var result in results)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await LoadAssignedCalendarAsync(result).ConfigureAwait(false);
        }

        return results;
    }

    /// <summary>
    /// Retrieves calendar events for a given calendar within the specified time period.
    /// Returns all events (single instances and recurring event occurrences) that overlap with the period.
    /// Note: Recurring events are expected to be synced as individual instances from the server.
    /// Series master events (parents) are filtered out as they should not be displayed directly.
    /// </summary>
    /// <param name="calendar">The calendar to retrieve events from.</param>
    /// <param name="period">The time period to query events for.</param>
    /// <returns>List of calendar items that fall within the requested period.</returns>
    public async Task<List<CalendarItem>> GetCalendarEventsAsync(IAccountCalendar calendar, ITimePeriod period)
    {
        // Fetch all non-hidden events for this calendar
        var accountEvents = await Connection.Table<CalendarItem>()
            .Where(x => x.CalendarId == calendar.Id && !x.IsHidden)
            .ToListAsync();

        var result = new List<CalendarItem>();

        foreach (var calendarItem in accountEvents)
        {
            // Skip series master events - they should not be displayed directly.
            // Individual instances are synced from the server and displayed instead.
            if (calendarItem.IsRecurringParent)
                continue;

            calendarItem.AssignedCalendar = calendar;

            var localPeriod = new TimeRange(calendarItem.LocalStartDate, calendarItem.LocalEndDate);

            // Check if the event overlaps with the requested local display period.
            if (localPeriod.OverlapsWith(period))
            {
                result.Add(calendarItem);
            }
        }

        return result;
    }

    public async Task<AccountCalendar> GetAccountCalendarAsync(Guid accountCalendarId)
    {
        var calendar = await Connection.GetAsync<AccountCalendar>(accountCalendarId);
        if (calendar != null)
        {
            calendar.MailAccount = await Connection.GetAsync<MailAccount>(calendar.AccountId);
        }
        return calendar;
    }

    public async Task<CalendarItem> GetCalendarItemAsync(Guid id)
    {
        var calendarItem = await Connection.FindWithQueryAsync<CalendarItem>(
            "SELECT * FROM CalendarItem WHERE Id = ?",
            id);

        await LoadAssignedCalendarAsync(calendarItem);

        return calendarItem;
    }

    public async Task<CalendarItem> GetCalendarItemByLinkKeyAsync(Guid accountId, string linkKey)
    {
        if (string.IsNullOrWhiteSpace(linkKey))
            return null;

        CalendarItem calendarItem = null;
        if (Guid.TryParse(linkKey, out var itemId))
            calendarItem = await GetCalendarItemAsync(itemId).ConfigureAwait(false);

        calendarItem ??= await Connection.FindWithQueryAsync<CalendarItem>(
            "SELECT CalendarItem.* FROM CalendarItem " +
            "INNER JOIN AccountCalendar ON AccountCalendar.Id = CalendarItem.CalendarId " +
            "WHERE AccountCalendar.AccountId = ? AND (CalendarItem.RemoteEventId = ? OR CalendarItem.RemoteEventId LIKE ? ESCAPE '!') " +
            "ORDER BY CalendarItem.RecurringCalendarItemId IS NOT NULL LIMIT 1",
            accountId,
            linkKey,
            EscapeLike(linkKey) + "::%").ConfigureAwait(false);

        await LoadAssignedCalendarAsync(calendarItem).ConfigureAwait(false);
        return calendarItem;
    }

    private static string EscapeLike(string value)
        => value.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_");

    public async Task<CalendarItem> GetCalendarItemAsync(Guid accountCalendarId, string remoteEventId)
    {
        var calendarItem = await FindCalendarItemByRemoteEventIdAsync(accountCalendarId, remoteEventId).ConfigureAwait(false);

        await LoadAssignedCalendarAsync(calendarItem);

        return calendarItem;
    }

    public Task<List<CalendarItem>> GetRecurringMastersAsync(Guid accountCalendarId)
        => Connection.Table<CalendarItem>()
            .Where(c => c.CalendarId == accountCalendarId && c.Recurrence != null && c.Recurrence != "" && c.RecurringCalendarItemId == null)
            .ToListAsync();

    public Task<List<CalendarItem>> GetRecurringChildrenAsync(Guid parentCalendarItemId)
        => Connection.Table<CalendarItem>()
            .Where(item => item.RecurringCalendarItemId == parentCalendarItemId && item.Id != parentCalendarItemId)
            .ToListAsync();

    public Task UpdateCalendarDeltaSynchronizationToken(Guid calendarId, string deltaToken)
    {
        return Connection.ExecuteAsync(
            "UPDATE AccountCalendar SET SynchronizationDeltaToken = ? WHERE Id = ?",
            deltaToken, calendarId);
    }

    /// <summary>
    /// Gets attendees for a calendar item.
    /// </summary>
    public Task<List<CalendarEventAttendee>> GetAttendeesAsync(Guid calendarEventTrackingId)
        => Connection.Table<CalendarEventAttendee>().Where(x => x.CalendarItemId == calendarEventTrackingId).ToListAsync();

    public async Task<List<CalendarEventAttendee>> ManageEventAttendeesAsync(Guid calendarItemId, List<CalendarEventAttendee> allAttendees)
    {
        await Connection.RunInTransactionAsync((connection) =>
        {
            // Clear all attendees.
            connection.Execute(
                "DELETE FROM CalendarEventAttendee WHERE CalendarItemId = ?",
                calendarItemId);

            // Insert new attendees.
            connection.InsertAll(allAttendees, typeof(CalendarEventAttendee));
        });

        return await Connection.Table<CalendarEventAttendee>().Where(a => a.CalendarItemId == calendarItemId).ToListAsync();
    }

    public async Task<CalendarItem> GetCalendarItemTargetAsync(CalendarItemTarget targetDetails)
    {
        var eventId = targetDetails.Item.Id;

        // Get the event by Id first (this already loads AssignedCalendar).
        var item = await GetCalendarItemAsync(eventId).ConfigureAwait(false);

        bool isRecurringChild = targetDetails.Item.IsRecurringChild;
        bool isRecurringParent = targetDetails.Item.IsRecurringParent;

        if (targetDetails.TargetType == CalendarEventTargetType.Single)
        {
            if (isRecurringChild)
            {
                if (item == null)
                {
                    // This occurrence doesn't exist in db - return the passed item.
                    // Ensure AssignedCalendar is loaded.
                    await LoadAssignedCalendarAsync(targetDetails.Item);
                    return targetDetails.Item;
                }
                else
                {
                    // Single exception occurrence of recurring event.
                    // Return the item.

                    return item;
                }
            }
            else if (isRecurringParent)
            {
                // Parent recurring events are never listed.
                Debugger.Break();
                return null;
            }
            else
            {
                // Single event.
                return item;
            }
        }
        else
        {
            // Series.

            if (isRecurringChild)
            {
                // Return the parent.
                return await GetCalendarItemAsync(targetDetails.Item.RecurringCalendarItemId.Value).ConfigureAwait(false);
            }
            else if (isRecurringParent)
                return item;
            else
            {
                // NA. Single events don't have series.
                Debugger.Break();
                return null;
            }
        }
    }

    /// <summary>
    /// Gets reminders for a calendar item.
    /// </summary>
    public Task<List<Reminder>> GetRemindersAsync(Guid calendarItemId)
        => Connection.Table<Reminder>().Where(r => r.CalendarItemId == calendarItemId).ToListAsync();

    public async Task SaveRemindersAsync(Guid calendarItemId, List<Reminder> reminders)
    {
        await Connection.RunInTransactionAsync((connection) =>
        {
            // Clear existing reminders for this calendar item
            connection.Execute(
                "DELETE FROM Reminder WHERE CalendarItemId = ?",
                calendarItemId);

            // Insert new reminders if any
            if (reminders != null && reminders.Count > 0)
            {
                connection.InsertAll(reminders, typeof(Reminder));
            }
        });
    }

    public async Task SnoozeCalendarItemAsync(Guid calendarItemId, DateTime snoozedUntilLocal)
    {
        await Connection.ExecuteAsync(
            $"UPDATE {nameof(CalendarItem)} SET {nameof(CalendarItem.SnoozedUntil)} = ? WHERE {nameof(CalendarItem.Id)} = ?",
            snoozedUntilLocal,
            calendarItemId).ConfigureAwait(false);

        // Heads that hand reminders to the operating system plan the snoozed one again.
        var calendarItem = await GetCalendarItemAsync(calendarItemId).ConfigureAwait(false);
        if (calendarItem != null)
            Messenger.Send(new CalendarItemUpdated(calendarItem, EntityUpdateSource.Server));
    }

    public async Task<List<CalendarReminderNotificationRequest>> CheckAndNotifyAsync(DateTime lastCheckLocal, DateTime nowLocal, ISet<string> sentReminderKeys, CancellationToken cancellationToken = default)
    {
        if (sentReminderKeys == null)
            return [];

        var candidates = await GetReminderCandidatesAsync().ConfigureAwait(false);

        var dueNotifications = new List<CalendarReminderNotificationRequest>();

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var effectiveTriggerTimeLocal = GetEffectiveReminderTriggerLocal(candidate);

            if (effectiveTriggerTimeLocal <= lastCheckLocal || effectiveTriggerTimeLocal > nowLocal)
                continue;

            var reminderKey = $"{candidate.CalendarItemId:N}:{candidate.ReminderDurationInSeconds}:{effectiveTriggerTimeLocal.Ticks}";
            if (!sentReminderKeys.Add(reminderKey))
                continue;

            var calendarItem = await GetCalendarItemAsync(candidate.CalendarItemId).ConfigureAwait(false);
            if (calendarItem == null)
                continue;

            dueNotifications.Add(new CalendarReminderNotificationRequest()
            {
                CalendarItem = calendarItem,
                ReminderDurationInSeconds = candidate.ReminderDurationInSeconds,
                ReminderKey = reminderKey,
                TriggerLocal = effectiveTriggerTimeLocal
            });
        }

        return dueNotifications;
    }

    public async Task<DateTime?> GetNextReminderTriggerAsync(DateTime afterLocal, CancellationToken cancellationToken = default)
    {
        var candidates = await GetReminderCandidatesAsync().ConfigureAwait(false);
        DateTime? next = null;

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The same trigger CheckAndNotifyAsync reports, so a scheduled wake-up finds the reminder due.
            var trigger = GetEffectiveReminderTriggerLocal(candidate);
            if (trigger > afterLocal && (next == null || trigger < next))
                next = trigger;
        }

        return next;
    }

    public async Task<List<CalendarReminderNotificationRequest>> GetUpcomingReminderTriggersAsync(DateTime fromLocal, DateTime untilLocal, int maximum, CancellationToken cancellationToken = default)
    {
        var candidates = await GetReminderCandidatesAsync().ConfigureAwait(false);
        var upcoming = candidates
            .Select(candidate => (Candidate: candidate, Trigger: GetEffectiveReminderTriggerLocal(candidate)))
            .Where(entry => entry.Trigger > fromLocal && entry.Trigger <= untilLocal)
            .OrderBy(entry => entry.Trigger)
            .Take(Math.Max(0, maximum))
            .ToList();

        var requests = new List<CalendarReminderNotificationRequest>(upcoming.Count);

        foreach (var (candidate, trigger) in upcoming)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var calendarItem = await GetCalendarItemAsync(candidate.CalendarItemId).ConfigureAwait(false);
            if (calendarItem == null)
                continue;

            requests.Add(new CalendarReminderNotificationRequest
            {
                CalendarItem = calendarItem,
                ReminderDurationInSeconds = candidate.ReminderDurationInSeconds,
                ReminderKey = $"{candidate.CalendarItemId:N}:{candidate.ReminderDurationInSeconds}:{trigger.Ticks}",
                TriggerLocal = trigger
            });
        }

        return requests;
    }

    private static DateTime GetEffectiveReminderTriggerLocal(CalendarReminderCandidate candidate)
    {
        // An all-day event starts at local midnight of its date wherever the user is, as the calendar
        // shows it, so "on the day at 09:00" fires on that day.
        var eventStartLocal = new CalendarItem
        {
            StartDate = candidate.StartDate,
            DurationInSeconds = candidate.DurationInSeconds,
            StartTimeZone = candidate.StartTimeZone
        }.GetLocalStartDate();
        var triggerTimeLocal = eventStartLocal.AddSeconds(-candidate.ReminderDurationInSeconds);
        return candidate.SnoozedUntil.HasValue
            ? MaxDateTime(triggerTimeLocal, candidate.SnoozedUntil.Value)
            : triggerTimeLocal;
    }

    private Task<List<CalendarReminderCandidate>> GetReminderCandidatesAsync()
        => Connection.QueryAsync<CalendarReminderCandidate>(
            @"
            SELECT
                c.Id AS CalendarItemId,
                c.StartDate,
                c.StartTimeZone,
                c.DurationInSeconds,
                r.DurationInSeconds AS ReminderDurationInSeconds,
                c.SnoozedUntil
            FROM CalendarItem c
            INNER JOIN Reminder r ON r.CalendarItemId = c.Id
            INNER JOIN AccountCalendar ac ON ac.Id = c.CalendarId
            INNER JOIN MailAccount ma ON ma.Id = ac.AccountId
            WHERE
                c.IsHidden = 0
                AND (ma.IsCalendarAccessEnabled = 1 OR ma.IsCalendarAccessGranted = 1)
                AND r.ReminderType = 0
                AND NOT (IFNULL(c.Recurrence, '') != '' AND c.RecurringCalendarItemId IS NULL)");

    #region Attachments

    public Task<List<CalendarAttachment>> GetAttachmentsAsync(Guid calendarItemId)
        => Connection.Table<CalendarAttachment>().Where(x => x.CalendarItemId == calendarItemId).ToListAsync();

    public async Task InsertOrReplaceAttachmentsAsync(List<CalendarAttachment> attachments)
    {
        if (attachments == null || attachments.Count == 0) return;

        foreach (var item in attachments)
        {
            // Check if an attachment with the same RemoteAttachmentId already exists for this calendar item
            // to avoid re-downloading already existing attachments.
            var existingAttachment = await Connection.Table<CalendarAttachment>()
                .FirstOrDefaultAsync(x => x.CalendarItemId == item.CalendarItemId
                                       && x.RemoteAttachmentId == item.RemoteAttachmentId);

            if (existingAttachment != null)
            {
                // Preserve the existing Id, IsDownloaded status, and LocalFilePath
                item.Id = existingAttachment.Id;
                item.IsDownloaded = existingAttachment.IsDownloaded;
                item.LocalFilePath = existingAttachment.LocalFilePath;
            }

            await Connection.InsertOrReplaceAsync(item, typeof(CalendarAttachment));
        }
    }

    public async Task MarkAttachmentDownloadedAsync(Guid attachmentId, string localFilePath)
    {
        var attachment = await Connection.Table<CalendarAttachment>().FirstOrDefaultAsync(x => x.Id == attachmentId);

        if (attachment == null) return;

        attachment.IsDownloaded = true;
        attachment.LocalFilePath = localFilePath;

        await Connection.UpdateAsync(attachment, typeof(CalendarAttachment));
    }

    public async Task DeleteAttachmentsAsync(Guid calendarItemId)
    {
        await Connection.ExecuteAsync("DELETE FROM CalendarAttachment WHERE CalendarItemId = ?", calendarItemId);
    }

    #endregion

    private static DateTime MaxDateTime(DateTime first, DateTime second)
        => first >= second ? first : second;

    private async Task<CalendarItem> FindCalendarItemByRemoteEventIdAsync(Guid calendarId, string remoteEventId)
    {
        if (string.IsNullOrWhiteSpace(remoteEventId))
            return null;

        var providerRemoteEventId = remoteEventId.GetProviderRemoteEventId();

        var exactMatch = await Connection.FindWithQueryAsync<CalendarItem>(
            """
            SELECT * FROM CalendarItem
            WHERE CalendarId = ? AND (RemoteEventId = ? OR RemoteEventId = ?)
            ORDER BY CASE WHEN RemoteEventId = ? THEN 0 ELSE 1 END
            LIMIT 1
            """,
            calendarId,
            remoteEventId,
            providerRemoteEventId,
            remoteEventId).ConfigureAwait(false);

        if (exactMatch != null)
            return exactMatch;

        var candidates = await Connection.QueryAsync<CalendarItem>(
            "SELECT * FROM CalendarItem WHERE CalendarId = ? AND substr(RemoteEventId, 1, ?) = ?",
            calendarId,
            providerRemoteEventId.Length + 2,
            $"{providerRemoteEventId}::").ConfigureAwait(false);

        // Only allow GUID tracking suffixes as aliases.
        // A series UID must never resolve to one of its CalDAV occurrences.
        return candidates.FirstOrDefault(item => string.Equals(item.RemoteEventId.GetProviderRemoteEventId(), providerRemoteEventId, StringComparison.Ordinal));
    }

    private sealed class CalendarReminderCandidate
    {
        public Guid CalendarItemId { get; set; }
        public DateTime StartDate { get; set; }
        public string StartTimeZone { get; set; }
        public double DurationInSeconds { get; set; }
        public long ReminderDurationInSeconds { get; set; }
        public DateTime? SnoozedUntil { get; set; }
    }
}
