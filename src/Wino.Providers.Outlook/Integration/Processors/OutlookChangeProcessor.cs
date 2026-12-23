using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Graph.Models;
using Serilog;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Extensions;
using Wino.Core.Extensions;
using Wino.Services;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Integration.Processors;
using Wino.Providers.Outlook.Extensions;
using Wino.Services.Interfaces;
using Reminder = Wino.Core.Domain.Entities.Calendar.Reminder;

namespace Wino.Providers.Outlook.Integration.Processors;

public class OutlookChangeProcessor(IDatabaseService databaseService, IMessenger messenger,
                                    IFolderService folderService,
                                    ICalendarService calendarService,
                                    IMailService mailService,
                                    IAccountService accountService,
                                    IMimeFileService mimeFileService,
                                    IContactService contactService = null,
                                    ITaskService taskService = null) : DefaultChangeProcessor(databaseService, messenger, folderService, mailService, calendarService, accountService, mimeFileService, contactService, taskService)
    , IOutlookChangeProcessor
{

    public Task<string> ResetAccountDeltaTokenAsync(Guid accountId)
        => AccountService.UpdateSyncIdentifierRawAsync(accountId, string.Empty);

    public async Task<string> ResetFolderDeltaTokenAsync(Guid folderId)
    {
        var folder = await FolderService.GetFolderAsync(folderId);

        folder.DeltaToken = null;

        await FolderService.UpdateFolderAsync(folder);

        return string.Empty;
    }

    public Task UpdateFolderDeltaSynchronizationIdentifierAsync(Guid folderId, string synchronizationIdentifier)
        => Connection.ExecuteAsync("UPDATE MailItemFolder SET DeltaToken = ? WHERE Id = ?", synchronizationIdentifier, folderId);

    public async Task ManageCalendarEventAsync(Event calendarEvent, AccountCalendar assignedCalendar, MailAccount organizerAccount)
    {
        // All event types are now handled: SingleInstance, SeriesMaster, Occurrence, and Exception.
        // Occurrences from CalendarView are individual instances that are saved separately.

        var savingItem = await CalendarService.GetCalendarItemAsync(assignedCalendar.Id, calendarEvent.Id);

        // Older batched creates returned mutable IDs. Correlate the server's immutable
        // ID with the original local item before considering this a new event.
        var clientTrackingId = calendarEvent.TransactionId.GetClientTrackingId();
        if (clientTrackingId.HasValue &&
            calendarEvent.Type is EventType.SingleInstance or EventType.SeriesMaster)
        {
            var createdItem = await CalendarService.GetCalendarItemAsync(clientTrackingId.Value).ConfigureAwait(false);
            if (createdItem?.CalendarId == assignedCalendar.Id &&
                createdItem.RemoteEventId.GetClientTrackingId() == clientTrackingId)
            {
                if (savingItem != null && savingItem.Id != createdItem.Id)
                    await MergeDuplicateCalendarItemAsync(createdItem, savingItem).ConfigureAwait(false);

                savingItem = createdItem;
            }
        }

        Guid savingItemId = Guid.Empty;
        bool isNewItem = savingItem == null;

        if (savingItem != null)
            savingItemId = savingItem.Id;
        else
        {
            savingItemId = Guid.NewGuid();
            savingItem = new CalendarItem() { Id = savingItemId };
        }

        var eventStartLocalDateTime = OutlookIntegratorExtensions.GetLocalDateTimeFromDateTimeTimeZone(calendarEvent.Start);
        var eventEndLocalDateTime = OutlookIntegratorExtensions.GetLocalDateTimeFromDateTimeTimeZone(calendarEvent.End);

        var durationInSeconds = (eventEndLocalDateTime - eventStartLocalDateTime).TotalSeconds;

        // Store the wall-clock values exactly as Outlook returned them for the event timezone.
        // Timed events are converted for display later, while all-day events stay as floating dates.
        savingItem.RemoteEventId = calendarEvent.Id.WithClientTrackingId(calendarEvent.TransactionId.GetClientTrackingId());
        savingItem.StartDate = eventStartLocalDateTime;
        savingItem.DurationInSeconds = durationInSeconds;

        // Store the timezone information from the event
        // This preserves the original timezone from Outlook, allowing proper reconstruction later
        // If no timezone is provided, null will indicate UTC
        savingItem.StartTimeZone = calendarEvent.Start?.TimeZone;
        savingItem.EndTimeZone = calendarEvent.End?.TimeZone;

        savingItem.Title = calendarEvent.Subject;
        savingItem.Description = calendarEvent.Body?.Content;
        savingItem.Location = calendarEvent.Location?.DisplayName;

        // Handle recurring event relationships for both Exception and Occurrence types
        if ((calendarEvent.Type == EventType.Exception || calendarEvent.Type == EventType.Occurrence) 
            && !string.IsNullOrEmpty(calendarEvent.SeriesMasterId))
        {
            // This is a recurring event instance (either an exception or a regular occurrence).
            // Link it to the parent series master.

            var parentEvent = await CalendarService.GetCalendarItemAsync(assignedCalendar.Id, calendarEvent.SeriesMasterId);

            if (parentEvent != null)
            {
                savingItem.RecurringCalendarItemId = parentEvent.Id;
            }
            else
            {
                // Parent not found yet - this can happen if occurrences sync before the series master.
                // We still save the event but without the parent link for now.
                Log.Warning($"Parent recurring event (SeriesMasterId: {calendarEvent.SeriesMasterId}) not found for event {calendarEvent.Id}. Event will be saved without parent link.");
            }
        }

        // Convert the recurrence pattern to string for parent recurring events.
        // Note: We store this for reference but don't use it to calculate occurrences.
        if (calendarEvent.Type == EventType.SeriesMaster && calendarEvent.Recurrence != null)
        {
            savingItem.Recurrence = OutlookIntegratorExtensions.ToRfc5545RecurrenceString(calendarEvent.Recurrence);
        }

        savingItem.HtmlLink = calendarEvent.WebLink;
        savingItem.DirectJoinLink = CalendarJoinLinkResolver.ResolveDirectJoinLink(
            calendarEvent.OnlineMeeting?.JoinUrl,
            savingItem.Description);
        savingItem.CalendarId = assignedCalendar.Id;
        savingItem.OrganizerEmail = calendarEvent.Organizer?.EmailAddress?.Address;
        savingItem.OrganizerDisplayName = calendarEvent.Organizer?.EmailAddress?.Name;
        savingItem.IsHidden = false;

        // Set timestamps
        if (calendarEvent.CreatedDateTime.HasValue)
            savingItem.CreatedAt = calendarEvent.CreatedDateTime.Value;

        if (calendarEvent.LastModifiedDateTime.HasValue)
            savingItem.UpdatedAt = calendarEvent.LastModifiedDateTime.Value;

        // Set visibility
        if (calendarEvent.Sensitivity != null)
        {
            savingItem.Visibility = calendarEvent.Sensitivity.Value switch
            {
                Sensitivity.Normal => CalendarItemVisibility.Public,
                Sensitivity.Personal => CalendarItemVisibility.Private,
                Sensitivity.Private => CalendarItemVisibility.Private,
                Sensitivity.Confidential => CalendarItemVisibility.Confidential,
                _ => CalendarItemVisibility.Public
            };
        }
        else
        {
            savingItem.Visibility = CalendarItemVisibility.Public;
        }

        // Set ShowAs status
        if (calendarEvent.ShowAs != null)
        {
            savingItem.ShowAs = calendarEvent.ShowAs.Value switch
            {
                Microsoft.Graph.Models.FreeBusyStatus.Free => CalendarItemShowAs.Free,
                Microsoft.Graph.Models.FreeBusyStatus.Tentative => CalendarItemShowAs.Tentative,
                Microsoft.Graph.Models.FreeBusyStatus.Busy => CalendarItemShowAs.Busy,
                Microsoft.Graph.Models.FreeBusyStatus.Oof => CalendarItemShowAs.OutOfOffice,
                Microsoft.Graph.Models.FreeBusyStatus.WorkingElsewhere => CalendarItemShowAs.WorkingElsewhere,
                _ => CalendarItemShowAs.Busy
            };
        }
        else
        {
            savingItem.ShowAs = CalendarItemShowAs.Busy;
        }

        // Set IsLocked based on whether the user is the organizer
        // Read-only events are those where the current user is not the organizer
        savingItem.IsLocked = calendarEvent.IsOrganizer.HasValue && !calendarEvent.IsOrganizer.Value;

        if (calendarEvent.ResponseStatus?.Response != null)
        {
            switch (calendarEvent.ResponseStatus.Response.Value)
            {
                // "None" is not a pending invitation: appointments and other people's events report it.
                case ResponseType.None:
                    savingItem.Status = CalendarItemStatus.Accepted;
                    break;
                case ResponseType.NotResponded:
                    // A read-only calendar or an invitation without a response request leaves nothing to answer.
                    savingItem.Status = assignedCalendar.IsReadOnly || calendarEvent.ResponseRequested == false
                        ? CalendarItemStatus.Accepted
                        : CalendarItemStatus.NotResponded;
                    break;
                case ResponseType.TentativelyAccepted:
                    savingItem.Status = CalendarItemStatus.Tentative;
                    break;
                case ResponseType.Accepted:
                case ResponseType.Organizer:
                    savingItem.Status = CalendarItemStatus.Accepted;
                    break;
                case ResponseType.Declined:
                    savingItem.Status = CalendarItemStatus.Cancelled;
                    savingItem.IsHidden = true;
                    break;
                default:
                    break;
            }
        }
        else
        {
            savingItem.Status = CalendarItemStatus.Accepted;
        }

        // Prepare attendees list
        List<CalendarEventAttendee> attendees = null;
        if (calendarEvent.Attendees != null)
        {
            // Pass the organizer's email address to properly identify the organizer in the attendees list
            string organizerEmail = calendarEvent.Organizer?.EmailAddress?.Address;
            attendees = calendarEvent.Attendees.Select(a => a.CreateAttendee(savingItemId, organizerEmail)).ToList();
        }

        // Prepare reminders list from Outlook event
        List<Reminder> reminders = null;
        if (calendarEvent.IsReminderOn.GetValueOrDefault() && calendarEvent.ReminderMinutesBeforeStart.HasValue)
        {
            var reminderMinutes = calendarEvent.ReminderMinutesBeforeStart.Value;
            var reminderDurationInSeconds = reminderMinutes * 60; // Convert minutes to seconds

            reminders = new List<Reminder>
            {
                new Reminder
                {
                    Id = Guid.NewGuid(),
                    CalendarItemId = savingItemId,
                    DurationInSeconds = reminderDurationInSeconds,
                    ReminderType = CalendarItemReminderType.Popup
                }
            };
        }

        // Prepare attachments metadata from Outlook event
        List<CalendarAttachment> attachments = null;
        if (calendarEvent.HasAttachments.GetValueOrDefault() && calendarEvent.Attachments != null)
        {
            attachments = calendarEvent.Attachments
                .Where(a => a != null && !string.IsNullOrEmpty(a.Name))
                .Select(a => new CalendarAttachment
                {
                    Id = Guid.NewGuid(),
                    CalendarItemId = savingItemId,
                    RemoteAttachmentId = a.Id,
                    FileName = a.Name,
                    Size = a.Size ?? 0,
                    ContentType = a.ContentType ?? "application/octet-stream",
                    IsDownloaded = false,
                    LocalFilePath = null,
                    LastModified = calendarEvent.LastModifiedDateTime ?? DateTimeOffset.UtcNow
                })
                .ToList();
        }

        // Set assigned calendar for navigation properties to work.
        savingItem.AssignedCalendar = assignedCalendar;

        // Use CalendarService to create or update the event
        if (isNewItem)
        {
            // New item - use CreateNewCalendarItemAsync
            await CalendarService.CreateNewCalendarItemAsync(savingItem, attendees).ConfigureAwait(false);
        }
        else
        {
            // Existing item - use UpdateCalendarItemAsync
            await CalendarService.UpdateCalendarItemAsync(savingItem, attendees).ConfigureAwait(false);
        }

        if (isNewItem)
        {
            await CalendarService.SaveRemindersAsync(savingItemId, reminders).ConfigureAwait(false);
        }
        else if (calendarEvent.IsReminderOn.HasValue)
        {
            // A reminder changed in another app replaces the one Outlook holds; reminders kept only in Wino stay.
            var storedReminders = await CalendarService.GetRemindersAsync(savingItemId).ConfigureAwait(false);
            var reconciled = ReminderSyncPlan.Reconcile(storedReminders, reminders, CalendarCapabilities.Outlook, savingItemId);
            if (reconciled != null)
                await CalendarService.SaveRemindersAsync(savingItemId, reconciled).ConfigureAwait(false);
        }

        // Save attachments metadata separately
        if (attachments != null && attachments.Count > 0)
        {
            await CalendarService.InsertOrReplaceAttachmentsAsync(attachments).ConfigureAwait(false);
        }
    }

    private async Task MergeDuplicateCalendarItemAsync(CalendarItem original, CalendarItem duplicate)
    {
        // Only the provider transaction ID establishes identity; titles and dates do not.
        // Keep local reminder choices, downloaded attachments and series relationships.
        await Connection.RunInTransactionAsync(connection =>
        {
            connection.Execute("UPDATE Reminder SET CalendarItemId = ? WHERE CalendarItemId = ?", original.Id, duplicate.Id);
            connection.Execute("UPDATE CalendarAttachment SET CalendarItemId = ? WHERE CalendarItemId = ?", original.Id, duplicate.Id);
            connection.Execute("UPDATE CalendarEventAttendee SET CalendarItemId = ? WHERE CalendarItemId = ?", original.Id, duplicate.Id);
            connection.Execute("UPDATE CalendarItem SET RecurringCalendarItemId = ? WHERE RecurringCalendarItemId = ?", original.Id, duplicate.Id);
            connection.Delete<CalendarItem>(duplicate.Id);
        }).ConfigureAwait(false);

        Messenger.Send(new CalendarItemDeleted(duplicate, EntityUpdateSource.Server));
    }
}
