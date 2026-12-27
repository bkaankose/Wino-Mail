#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Services.Mcp;

internal sealed partial class McpTools
{
    private const int MaximumReminderMinutes = 40320;

    private async Task<McpToolResult> CreateEventAsync(McpCall call)
    {
        var args = call.Args;
        var calendarId = args.RequiredId("calendar_id");
        var title = args.RequiredString("title");
        var start = args.RequiredDate("start");
        var end = args.RequiredDate("end");
        var isAllDay = args.Bool("all_day") == true;
        if (isAllDay)
        {
            // The last day is part of the event, as in the editor; the stored end is the day after it.
            (start, end) = (start.Date, end.Date.AddDays(1));
        }

        if (end <= start)
            throw new McpInputException("'end' must be after 'start'.");

        var (calendar, account) = await RequireCalendarAsync(calendarId, call.Ct).ConfigureAwait(false);
        if (calendar.IsReadOnly)
            throw new McpInputException("This calendar is read-only. Use a calendar with can_edit true from list_accounts.");

        var guests = args.Addresses("attendees");
        var location = args.String("location") ?? string.Empty;
        var notes = args.String("notes");
        if (guests.Count > 0)
        {
            var facts = new List<McpApprovalFact> { new(Translator.McpApproval_When, When(start, end, isAllDay)) };
            if (location.Length > 0)
                facts.Add(new McpApprovalFact(Translator.McpApproval_Where, location));
            facts.Add(new McpApprovalFact(Translator.McpApproval_Guests, string.Join(", ", guests.Select(static guest => Person(guest.Name, guest.Address)))));
            facts.Add(new McpApprovalFact(Translator.McpApproval_Calendar, $"{calendar.Name}, {account.Name}"));
            if (notes is not null)
                facts.Add(new McpApprovalFact(Translator.McpApproval_Notes, notes));

            if (!await AskAboutEventAsync(call, Translator.McpApproval_InviteTitle, title, facts, Translator.McpApproval_Send, Translator.McpApproval_DontSend).ConfigureAwait(false))
                return Declined();
        }

        long? reminder = args.Int("reminder_minutes", 0, MaximumReminderMinutes) is { } minutes
            ? minutes * 60L
            : calendar.ResolveDefaultReminder(_preferences.DefaultReminderDurationInSeconds);
        var created = new CalendarEventComposeResult
        {
            CalendarId = calendar.Id,
            AccountId = account.Id,
            Title = title,
            Location = location,
            HtmlNotes = ToNotesHtml(notes),
            StartDate = start,
            EndDate = end,
            IsAllDay = isAllDay,
            TimeZoneId = TimeZoneInfo.Local.Id,
            ShowAs = calendar.DefaultShowAs,
            SelectedReminders = reminder is { } seconds ? [CreateReminder(seconds)] : [],
            Attendees = guests.ConvertAll(static guest => new CalendarEventAttendee
            {
                Id = Guid.NewGuid(),
                Name = guest.Name ?? string.Empty,
                Email = guest.Address,
                AttendenceStatus = AttendeeStatus.NeedsAction
            })
        };

        var period = new Itenso.TimePeriod.TimeRange(start.AddDays(-1), end.AddDays(1));
        async Task<List<CalendarItem>> FindSameAsync()
            => (await _calendars.GetCalendarEventsAsync(calendar, period).ConfigureAwait(false) ?? []).FindAll(item => item.Title == title && item.LocalStartDate == start);
        var known = (await FindSameAsync().ConfigureAwait(false)).Select(static item => item.Id).ToHashSet();

        var result = await _requests.ExecuteAsync(new CalendarOperationPreparationRequest(CalendarSynchronizerOperation.CreateEvent, ComposeResult: created)).ConfigureAwait(false);
        if (result.Error is { } error)
            return Refused(error);

        Record(call, Translator.McpActivity_CreateEvent, account.Name, title);
        var stored = await WaitForAsync(async () => (await FindSameAsync().ConfigureAwait(false)).Find(item => !known.Contains(item.Id)), call.Ct).ConfigureAwait(false);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            if (stored is null)
            {
                writer.WriteString("note", "The server has not confirmed the event yet. Look with list_events; do not create it again.");
                return;
            }

            writer.WriteString("event_id", stored.Id);
            if (guests.Count > 0)
                writer.WriteString("note", "The guests get an invitation.");
        });
    }

    private async Task<McpToolResult> UpdateEventAsync(McpCall call)
    {
        var args = call.Args;
        var item = await RequireEventAsync(args.RequiredId("event_id"), call.Ct).ConfigureAwait(false);
        var original = await RequireEventAsync(item.Id, call.Ct).ConfigureAwait(false);
        var (calendar, account) = await RequireCalendarAsync(item.CalendarId, call.Ct).ConfigureAwait(false);
        if (calendar.IsReadOnly || item.IsLocked)
            throw new McpInputException("This event is read-only. Only its organizer can change it.");

        var attendees = await _calendars.GetAttendeesAsync(item.EventTrackingId).ConfigureAwait(false) ?? [];
        var guests = attendees.Where(person => !IsSame(person.Email, account.Address) && !person.IsOrganizer).ToList();
        if (!calendar.IsAdded && !IsOrganizer(item, account))
            throw new McpInputException("Someone else organizes this event, so the user cannot change it. Use respond_to_invitation.");

        var facts = new List<McpApprovalFact>();
        if (args.String("title") is { } title && title != item.Title)
        {
            item.Title = title;
            facts.Add(new McpApprovalFact(Translator.McpApproval_NewTitle, title));
        }

        if (args.String("location") is { } location && location != item.Location)
        {
            item.Location = location;
            facts.Add(new McpApprovalFact(Translator.McpApproval_Where, location));
        }

        if (args.Text("notes") is { } notes)
        {
            item.Description = ToNotesHtml(notes);
            facts.Add(new McpApprovalFact(Translator.McpApproval_Notes, notes));
        }

        if (args.Date("start") is not null || args.Date("end") is not null)
        {
            var isAllDay = item.IsAllDayEvent;
            var start = args.Date("start") ?? item.LocalStartDate;
            var end = args.Date("end") ?? start + (item.LocalEndDate - item.LocalStartDate);
            if (isAllDay)
                (start, end) = (start.Date, args.Date("end") is { } lastDay ? lastDay.Date.AddDays(1) : end.Date);
            if (end <= start)
                throw new McpInputException("'end' must be after 'start'.");

            item.StartDate = isAllDay ? start : start.ToTimeZoneFromLocal(item.StartTimeZone);
            item.DurationInSeconds = (end - start).TotalSeconds;
            facts.Add(new McpApprovalFact(Translator.McpApproval_When, When(start, end, isAllDay)));
        }

        var reminders = await _calendars.GetRemindersAsync(item.Id).ConfigureAwait(false) ?? [];
        var newReminders = args.Int("reminder_minutes", 0, MaximumReminderMinutes) is { } minutes ? [CreateReminder(minutes * 60L)] : reminders;
        if (facts.Count == 0 && ReferenceEquals(newReminders, reminders))
            throw new McpInputException("Nothing changes. Give at least one field with a new value.");

        // A reminder is the user's own; everything else reaches the guests.
        if (guests.Count > 0 && facts.Count > 0)
        {
            facts.Add(new McpApprovalFact(Translator.McpApproval_Guests, string.Join(", ", guests.Select(static guest => Person(guest.Name, guest.Email)))));
            if (!await AskAboutEventAsync(call, Translator.McpApproval_ChangeEventTitle, original.Title, facts, Translator.McpApproval_Change, Translator.McpApproval_DontChange).ConfigureAwait(false))
                return Declined();
        }

        var result = await _requests.ExecuteAsync(new CalendarOperationPreparationRequest(
            CalendarSynchronizerOperation.UpdateEvent, item, attendees,
            OriginalItem: original,
            OriginalAttendees: await _calendars.GetAttendeesAsync(item.EventTrackingId).ConfigureAwait(false) ?? [],
            Reminders: newReminders,
            OriginalReminders: reminders)).ConfigureAwait(false);
        if (result.Error is { } error)
            return Refused(error);

        Record(call, Translator.McpActivity_UpdateEvent, account.Name, item.Title);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            writer.WriteString("event_id", item.Id);
        });
    }

    private async Task<McpToolResult> RespondToInvitationAsync(McpCall call)
    {
        var args = call.Args;
        var (operation, status, format, accept, decline) = args.RequiredString("response") switch
        {
            "accept" => (CalendarSynchronizerOperation.AcceptEvent, AttendeeStatus.Accepted, Translator.McpApproval_AcceptTitle, Translator.McpApproval_Accept, Translator.McpApproval_DontSend),
            "tentative" => (CalendarSynchronizerOperation.TentativeEvent, AttendeeStatus.Tentative, Translator.McpApproval_TentativeTitle, Translator.McpApproval_Send, Translator.McpApproval_DontSend),
            "decline" => (CalendarSynchronizerOperation.DeclineEvent, AttendeeStatus.Declined, Translator.McpApproval_DeclineTitle, Translator.McpApproval_Decline, Translator.McpApproval_DontSend),
            _ => throw new McpInputException("'response' must be accept, tentative or decline.")
        };

        var message = args.String("message");
        if (args.Id("mail_id") is { } mailId)
        {
            if (args.Has("event_id"))
                throw new McpInputException("Give event_id or mail_id, not both.");
            return await RespondToInvitationMailAsync(call, mailId, status, format, accept, decline, message).ConfigureAwait(false);
        }

        if (!args.Has("event_id"))
            throw new McpInputException("Give event_id from list_events, or mail_id of the invitation mail from search_mail.");

        var item = await RequireEventAsync(args.RequiredId("event_id"), call.Ct).ConfigureAwait(false);
        var (calendar, account) = await RequireCalendarAsync(item.CalendarId, call.Ct).ConfigureAwait(false);
        if (IsOrganizer(item, account))
            throw new McpInputException("The user organizes this event, so there is no invitation to answer.");
        if (calendar.IsReadOnly)
            throw new McpInputException("This calendar is read-only, so Wino cannot send an answer.");

        var facts = new List<McpApprovalFact>
        {
            new(Translator.McpApproval_When, When(item.LocalStartDate, item.LocalEndDate, item.IsAllDayEvent)),
            new(Translator.McpApproval_Organizer, Person(item.OrganizerDisplayName, item.OrganizerEmail))
        };
        if (message is not null)
            facts.Add(new McpApprovalFact(Translator.McpApproval_Message, message));

        if (!await AskAboutEventAsync(call, format, item.Title, facts, accept, decline).ConfigureAwait(false))
            return Declined();

        var result = await _requests.ExecuteAsync(new CalendarOperationPreparationRequest(operation, item, ResponseMessage: message ?? string.Empty)).ConfigureAwait(false);
        if (result.Error is { } error)
            return Refused(error);

        Record(call, Translator.McpActivity_Respond, account.Name, item.Title);
        return McpToolResult.Done("The answer was sent.");
    }

    /// <summary>Answers as the invitation card of the reader does: many servers put an event in the calendar only after the answer.</summary>
    private async Task<McpToolResult> RespondToInvitationMailAsync(McpCall call, Guid mailId, AttendeeStatus response, string titleFormat, string accept, string decline, string? comment)
    {
        var mail = await RequireMailAsync(mailId).ConfigureAwait(false);
        var message = await _executor.ReadMessageAsync(mail, call.Ct).ConfigureAwait(false)
            ?? throw new McpInputException("Wino could not download this mail. The server cannot be reached, or the mail was deleted.");
        var state = await _invitations.GetStateAsync(mail, message, call.Ct).ConfigureAwait(false)
            ?? throw new McpInputException("This mail is not a meeting invitation.");
        if (state.IsOrganizer)
            throw new McpInputException("The user organizes this event, so there is no invitation to answer.");
        if (!state.CanRespond)
            throw new McpInputException($"Wino cannot answer this invitation. {state.UnavailableReason}".TrimEnd());

        var invitation = state.Invitation;
        var facts = new List<McpApprovalFact>();
        if (InvitationTimes(invitation) is var (start, end))
            facts.Add(new McpApprovalFact(Translator.McpApproval_When, When(start, end, invitation.IsAllDay)));
        facts.Add(new McpApprovalFact(Translator.McpApproval_Organizer, Person(invitation.OrganizerName, invitation.OrganizerEmail)));
        if (comment is not null)
            facts.Add(new McpApprovalFact(Translator.McpApproval_Message, comment));

        if (!await AskAboutEventAsync(call, titleFormat, invitation.Summary, facts, accept, decline).ConfigureAwait(false))
            return Declined();

        try
        {
            state = await _invitations.RespondAsync(mail, message, response, comment, CancellationToken.None).ConfigureAwait(false);
        }
        catch (MailInvitationException ex)
        {
            Logger.Warning(ex, "Wino could not answer an invitation for an MCP app.");
            return McpToolResult.Fail(ex.Message);
        }

        Record(call, Translator.McpActivity_Respond, mail.AssignedAccount.Name, invitation.Summary);
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("status", "done");
            writer.WriteString("detail", "The answer was sent.");
            if (state.CalendarItemId is { } eventId)
                writer.WriteString("event_id", eventId);
        });
    }

    private static (DateTime Start, DateTime End)? InvitationTimes(MailInvitation invitation)
    {
        if (invitation.Start is not { } start)
            return null;

        var end = invitation.End ?? (invitation.IsAllDay ? start.AddDays(1) : start);
        return invitation.IsAllDay ? (start.Date, end.Date) : (start.LocalDateTime, end.LocalDateTime);
    }

    private static async Task<bool> AskAboutEventAsync(McpCall call, string titleFormat, string eventTitle, List<McpApprovalFact> facts, string accept, string decline)
        => (await call.AskAsync(new McpApprovalRequest(Guid.NewGuid(), McpApprovalKind.Event, call.App.Name,
            string.Format(CultureInfo.CurrentCulture, titleFormat, call.App.Name), accept, decline)
        {
            Detail = eventTitle,
            Facts = facts
        }).ConfigureAwait(false)).IsApproved;

    private async Task<(AccountCalendar Calendar, MailAccount Account)> RequireCalendarAsync(Guid id, CancellationToken ct)
    {
        foreach (var account in await SharedAccountsAsync(ct).ConfigureAwait(false))
        {
            if ((await _queries.GetCalendarsAsync(account.Id, ct).ConfigureAwait(false)).FirstOrDefault(calendar => calendar.Id == id) is { } calendar)
                return (calendar, account);
        }

        throw new McpInputException("No shared calendar has this id. Call list_accounts.");
    }

    private async Task<CalendarItem> RequireEventAsync(Guid id, CancellationToken ct)
    {
        if (await _calendars.GetCalendarItemAsync(id).ConfigureAwait(false) is not { IsHidden: false } item)
            throw new McpInputException("No event has this id now. Call list_events again.");

        item.AssignedCalendar ??= (await RequireCalendarAsync(item.CalendarId, ct).ConfigureAwait(false)).Calendar;
        return item;
    }

    private static Reminder CreateReminder(long seconds) => new() { Id = Guid.NewGuid(), DurationInSeconds = seconds, ReminderType = CalendarItemReminderType.Popup };

    private static string ToNotesHtml(string? notes)
        => string.IsNullOrWhiteSpace(notes) ? string.Empty : $"<div>{WebUtility.HtmlEncode(notes.Trim()).ReplaceLineEndings("<br>")}</div>";

    private static string When(DateTime start, DateTime end, bool isAllDay)
    {
        var culture = CultureInfo.CurrentCulture;
        if (isAllDay)
        {
            var lastDay = end.AddDays(-1);
            return lastDay <= start.Date ? start.ToString("D", culture) : $"{start.ToString("D", culture)} – {lastDay.ToString("D", culture)}";
        }

        return start.Date == end.Date
            ? $"{start.ToString("f", culture)} – {end.ToString("t", culture)}"
            : $"{start.ToString("f", culture)} – {end.ToString("f", culture)}";
    }

    private static McpToolResult Refused(Exception error)
    {
        Logger.Warning(error, "Wino could not make an MCP calendar change.");
        return McpToolResult.Fail("Wino could not make this change in the calendar. Tell the user.");
    }
}
