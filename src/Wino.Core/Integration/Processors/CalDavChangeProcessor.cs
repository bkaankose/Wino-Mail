using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Services;
using Wino.Services.Interfaces;

namespace Wino.Core.Integration.Processors;

/// <summary>
/// The ICS calendar store behind <see cref="ICalDavChangeProcessor"/>. CalDAV, local calendars and mail invitations write
/// through it for every provider; the IMAP change processor derives from it.
/// </summary>
public partial class CalDavChangeProcessor : DefaultChangeProcessor, ICalDavChangeProcessor
{
    private readonly ICalendarIcsFileService _calendarIcsFileService;

    public CalDavChangeProcessor(IDatabaseService databaseService, IMessenger messenger,
                                 IFolderService folderService,
                                 IMailService mailService,
                                 IAccountService accountService,
                                 ICalendarService calendarService,
                                 IMimeFileService mimeFileService,
                                 ICalendarIcsFileService calendarIcsFileService,
                                 IContactService contactService = null,
                                 ITaskService taskService = null,
                                 IApplicationConfiguration applicationConfiguration = null) : base(databaseService, messenger, folderService, mailService, calendarService, accountService, mimeFileService, contactService, taskService)
    {
        _calendarIcsFileService = calendarIcsFileService;
        _applicationConfiguration = applicationConfiguration;
    }

    public async Task ManageCalendarEventAsync(CalDavCalendarEvent calendarEvent, AccountCalendar assignedCalendar, MailAccount organizerAccount)
    {
        if (calendarEvent == null || assignedCalendar == null)
            return;

        var existingItem = await CalendarService.GetCalendarItemAsync(assignedCalendar.Id, calendarEvent.RemoteEventId).ConfigureAwait(false);
        var isNewItem = existingItem == null;
        var savingItemId = existingItem?.Id ?? Guid.NewGuid();
        var savingItem = existingItem ?? new CalendarItem { Id = savingItemId };

        CalDavEventMapper.Apply(savingItem, calendarEvent, assignedCalendar, organizerAccount);

        if (!string.IsNullOrWhiteSpace(calendarEvent.SeriesMasterRemoteEventId))
        {
            var parentEvent = await CalendarService
                .GetCalendarItemAsync(assignedCalendar.Id, calendarEvent.SeriesMasterRemoteEventId)
                .ConfigureAwait(false);

            if (parentEvent != null)
            {
                savingItem.RecurringCalendarItemId = parentEvent.Id;
            }
        }
        else
        {
            savingItem.RecurringCalendarItemId = null;
        }

        var attendees = CalDavEventMapper.CreateAttendees(calendarEvent, savingItemId);
        var reminders = CalDavEventMapper.CreateReminders(calendarEvent, savingItemId);

        if (isNewItem)
        {
            await CalendarService.CreateNewCalendarItemAsync(savingItem, attendees).ConfigureAwait(false);
        }
        else
        {
            await CalendarService.UpdateCalendarItemAsync(savingItem, attendees).ConfigureAwait(false);
        }

        if (isNewItem)
        {
            await CalendarService.SaveRemindersAsync(savingItemId, reminders).ConfigureAwait(false);
        }
        else if (reminders.Count > 0)
        {
            // Alarms changed in another client replace the reminders the server holds; reminders kept
            // only in Wino stay. A resource without alarms leaves the stored reminders alone, because
            // reminders chosen before Wino wrote alarms never reached the server.
            var storedReminders = await CalendarService.GetRemindersAsync(savingItemId).ConfigureAwait(false);
            var reconciled = ReminderSyncPlan.Reconcile(storedReminders, reminders, CalendarCapabilities.CalDavDefault, savingItemId);
            if (reconciled != null)
                await CalendarService.SaveRemindersAsync(savingItemId, reconciled).ConfigureAwait(false);
        }

        await SaveCalDavAttachmentsAsync(savingItemId, calendarEvent).ConfigureAwait(false);
    }

    public Task SaveCalendarItemIcsAsync(Guid accountId, Guid calendarId, Guid calendarItemId, string remoteEventId, string remoteResourceHref, string eTag, string icsContent)
        => _calendarIcsFileService.SaveCalendarItemIcsAsync(accountId, calendarId, calendarItemId, remoteEventId, remoteResourceHref, eTag, icsContent);

    public Task<CalDavResourceSnapshot> GetCalendarItemIcsAsync(Guid accountId, Guid calendarId, Guid calendarItemId)
        => _calendarIcsFileService.GetCalendarItemIcsAsync(accountId, calendarId, calendarItemId);

    public Task<string> GetCalendarItemIcsETagAsync(Guid accountId, Guid calendarId, Guid calendarItemId)
        => _calendarIcsFileService.GetCalendarItemIcsETagAsync(accountId, calendarId, calendarItemId);

    public Task DeleteCalendarItemIcsAsync(Guid accountId, Guid calendarItemId)
        => _calendarIcsFileService.DeleteCalendarItemIcsAsync(accountId, calendarItemId);

    public Task DeleteCalendarIcsForCalendarAsync(Guid accountId, Guid calendarId)
        => _calendarIcsFileService.DeleteCalendarIcsForCalendarAsync(accountId, calendarId);

    public Task<IReadOnlyList<CalendarIcsShadow>> GetCalendarIcsShadowsAsync(Guid accountId, Guid calendarId)
        => _calendarIcsFileService.GetCalendarIcsShadowsAsync(accountId, calendarId);

    public override async Task DeleteCalendarItemAsync(Guid calendarItemId)
    {
        var item = await CalendarService.GetCalendarItemAsync(calendarItemId).ConfigureAwait(false);
        if (item == null)
            return;

        await _calendarIcsFileService.DeleteCalendarItemIcsAsync(item.AssignedCalendar?.AccountId ?? Guid.Empty, calendarItemId).ConfigureAwait(false);
        await base.DeleteCalendarItemAsync(calendarItemId).ConfigureAwait(false);
    }

    public override async Task DeleteCalendarItemAsync(string calendarRemoteEventId, Guid calendarId)
    {
        var item = await CalendarService.GetCalendarItemAsync(calendarId, calendarRemoteEventId).ConfigureAwait(false);
        if (item == null)
            return;

        await DeleteCalendarItemAsync(item.Id).ConfigureAwait(false);
    }
}
