#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Calendar.Scheduling;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Tasks;
using Wino.Services.Extensions;
using Wino.Tuval.Extraction;
using Wino.Tuval.Mime;
using Wino.Tuval.Primitives;

namespace Wino.Core.Services.Mcp;

internal sealed partial class McpTools
{
    private const int MaximumSearchHits = 200;
    private const int DefaultReadCharacters = 20000;
    private static readonly MailTextTools TextTools = new();
    private static readonly HashSet<SpecialFolderType> UnsearchedFolders = [SpecialFolderType.Draft, SpecialFolderType.Deleted, SpecialFolderType.Junk];

    // ---- accounts and folders ------------------------------------------------------------------------------------

    private async Task<McpToolResult> ListAccountsAsync(McpCall call)
    {
        var accounts = await SharedAccountsAsync(call.Ct).ConfigureAwait(false);
        var calendars = new Dictionary<Guid, IReadOnlyList<AccountCalendar>>();
        var lists = new Dictionary<Guid, IReadOnlyList<AccountTaskList>>();
        foreach (var account in accounts)
        {
            calendars[account.Id] = await _queries.GetCalendarsAsync(account.Id, call.Ct).ConfigureAwait(false);
            lists[account.Id] = await _queries.GetTaskListsAsync(account.Id, call.Ct).ConfigureAwait(false);
        }

        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("accounts");
            foreach (var account in accounts)
            {
                writer.WriteStartObject();
                writer.WriteString("id", account.Id);
                writer.WriteString("name", account.Name);
                writer.WriteString("address", account.Address);
                writer.WriteString("provider", ProviderName(account.ProviderType));

                writer.WriteStartArray("calendars");
                foreach (var calendar in calendars[account.Id])
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", calendar.Id);
                    writer.WriteString("name", calendar.Name);
                    writer.WriteBoolean("can_edit", !calendar.IsReadOnly);
                    writer.WriteBoolean("default", calendar.IsPrimary);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                writer.WriteStartArray("task_lists");
                foreach (var list in lists[account.Id])
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", list.Id);
                    writer.WriteString("name", list.Title);
                    writer.WriteBoolean("default", list.IsDefault);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private static string ProviderName(MailProviderType type) => type switch
    {
        MailProviderType.Outlook => "outlook",
        MailProviderType.Gmail => "gmail",
        MailProviderType.POP3 => "pop3",
        MailProviderType.Exchange => "exchange",
        _ => "imap"
    };

    private async Task<McpToolResult> ListFoldersAsync(McpCall call)
    {
        var account = await RequireAccountAsync(call.Args.RequiredId("account_id"), call.Ct).ConfigureAwait(false);
        var folders = await _queries.GetFoldersAsync(account.Id, call.Ct).ConfigureAwait(false);
        var categories = await _categories.GetCategoriesAsync(account.Id).ConfigureAwait(false) ?? [];
        var byRemoteId = folders.Where(static folder => !string.IsNullOrEmpty(folder.RemoteFolderId)).GroupBy(static folder => folder.RemoteFolderId).ToDictionary(static group => group.Key, static group => group.First());

        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("folders");
            foreach (var folder in folders.Where(static folder => !folder.IsHidden && !folder.IsContainer))
            {
                writer.WriteStartObject();
                writer.WriteString("id", folder.Id);
                writer.WriteString("name", folder.ResolvedDisplayName);
                writer.WriteString("role", Role(folder.SpecialFolderType));
                var path = FolderPath(folder, byRemoteId);
                if (path != folder.ResolvedDisplayName)
                    writer.WriteString("path", path);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("categories");
            foreach (var category in categories)
            {
                writer.WriteStartObject();
                writer.WriteString("id", category.Id);
                writer.WriteString("name", category.Name);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private static string FolderPath(MailItemFolder folder, Dictionary<string, MailItemFolder> byRemoteId)
    {
        var path = folder.ResolvedDisplayName;
        var parentId = folder.ParentRemoteFolderId;
        for (var depth = 0; depth < 10 && !string.IsNullOrEmpty(parentId) && byRemoteId.TryGetValue(parentId, out var parent); depth++)
        {
            path = $"{parent.ResolvedDisplayName}/{path}";
            parentId = parent.ParentRemoteFolderId;
        }

        return path;
    }

    private static string Role(SpecialFolderType type) => type switch
    {
        SpecialFolderType.Inbox => "inbox",
        SpecialFolderType.Sent => "sent",
        SpecialFolderType.Draft => "drafts",
        SpecialFolderType.Archive => "archive",
        SpecialFolderType.Deleted => "deleted",
        SpecialFolderType.Junk => "junk",
        _ => "other"
    };

    // ---- mail ----------------------------------------------------------------------------------------------------

    private sealed record MailFilter(bool? Unread, bool? Flagged, DateTime? After, DateTime? Before)
    {
        public bool Matches(MailCopy mail)
            => (Unread is not { } unread || mail.IsRead != unread)
               && (Flagged is not { } flagged || mail.IsFlagged == flagged)
               && (After is not { } after || mail.CreationDate.ToLocalTime() >= after)
               && (Before is not { } before || mail.CreationDate.ToLocalTime() < before);
    }

    private async Task<McpToolResult> SearchMailAsync(McpCall call)
    {
        var args = call.Args;
        var limit = args.Int("limit", 1, 50) ?? 20;
        var skip = 0;
        if (args.String("cursor") is { } cursor && (!int.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out skip) || skip > 100_000))
            throw new McpInputException("'cursor' must be the next_cursor of the last result.");

        var folders = await SearchedFoldersAsync(call).ConfigureAwait(false);
        var filter = new MailFilter(args.Bool("unread"), args.Bool("flagged"), args.Date("after"), args.Date("before"));
        var wanted = skip + limit + 1;
        var found = args.String("query") is { } query
            ? await FindAsync(query, folders, filter, wanted, call.Ct).ConfigureAwait(false)
            : await FetchNewestAsync(folders, new AdvancedSearchKeywordQuery(string.Empty, string.Empty, false, false), filter, wanted, call.Ct).ConfigureAwait(false);

        var page = found.Skip(skip).Take(limit).ToList();
        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("mails");
            foreach (var mail in page)
            {
                writer.WriteStartObject();
                writer.WriteString("id", mail.UniqueId);
                writer.WriteString("account_id", mail.AssignedAccount.Id);
                writer.WriteString("folder", mail.AssignedFolder?.ResolvedDisplayName);
                writer.WriteString("from", Person(mail.FromName, mail.FromAddress));
                writer.WriteString("subject", mail.Subject);
                WriteUtc(writer, "date", mail.CreationDate);
                writer.WriteBoolean("unread", !mail.IsRead);
                writer.WriteBoolean("flagged", mail.IsFlagged);
                writer.WriteBoolean("attachments", mail.HasAttachments);
                writer.WriteString("preview", mail.PreviewText);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            if (found.Count > skip + limit)
                writer.WriteString("next_cursor", (skip + limit).ToString(CultureInfo.InvariantCulture));
            else
                writer.WriteNull("next_cursor");
        });
    }

    private async Task<List<MailItemFolder>> SearchedFoldersAsync(McpCall call)
    {
        var folders = new List<MailItemFolder>();
        foreach (var account in await SelectedAccountsAsync(call).ConfigureAwait(false))
            folders.AddRange(await _queries.GetFoldersAsync(account.Id, call.Ct).ConfigureAwait(false));

        if (call.Args.Id("folder_id") is { } folderId)
            return folders.Find(folder => folder.Id == folderId) is { } one ? [one] : throw new McpInputException("No folder has this id. Call list_folders.");

        return folders.Where(static folder => !folder.IsHidden && !UnsearchedFolders.Contains(folder.SpecialFolderType)).ToList();
    }

    private async Task<List<MailCopy>> FindAsync(string query, List<MailItemFolder> folders, MailFilter filter, int wanted, CancellationToken ct)
    {
        if (_search is null)
            return await FetchNewestAsync(folders, new AdvancedSearchKeywordQuery(query, string.Empty, false, false), filter, wanted, ct).ConfigureAwait(false);

        var result = await _search.SearchAsync(new AdvancedSearchRequest(query, folders.ConvertAll(static folder => folder.Id), MaximumSearchHits), ct).ConfigureAwait(false);
        if (result.Status != AdvancedSearchResultStatus.Ok)
        {
            var keywords = _search.Parse(query).ToKeywordQuery();
            return keywords.SkipsKeywordSearch ? [] : await FetchNewestAsync(folders, keywords, filter, wanted, ct).ConfigureAwait(false);
        }

        // The copies come back bare; the mail list query puts the account and the folder on them.
        var copies = await _mails.GetMailCopiesByUniqueIdsAsync(result.Hits.SelectMany(static hit => hit.UniqueIds).Distinct().ToList()).ConfigureAwait(false);
        var hitPage = await _mails.FetchMailPageAsync(
            new MailListInitializationOptions(
                folders.Cast<IMailItemFolder>().ToList(), FilterOptionType.All, SortingOptionType.ReceiveDate,
                CreateThreads: false, IsFocusedOnly: null, SearchQuery: string.Empty, PreFetchMailCopies: copies, PreservePreFetchedOrder: true),
            cancellationToken: ct).ConfigureAwait(false);
        var byId = hitPage.Items.Where(static mail => mail.AssignedAccount is not null).ToDictionary(static mail => mail.UniqueId);

        // One message can sit in several folders; the first copy stands for it.
        var found = result.Hits
            .Select(hit => hit.UniqueIds.Select(id => byId.GetValueOrDefault(id)).FirstOrDefault(static mail => mail is not null))
            .OfType<MailCopy>()
            .Where(filter.Matches)
            .ToList();

        // The index knows only mail whose content is on this computer, so the rest is searched by sender, subject and preview.
        // An operator that this search cannot apply would bring mail that does not fit.
        var remaining = result.Query.ToKeywordQuery();
        if (!remaining.HasUnmappedOperators)
            found.AddRange(await FetchNewestAsync(folders, remaining, filter, wanted, ct).ConfigureAwait(false));

        return found.DistinctBy(static mail => (mail.AssignedAccount.Id, mail.Id)).ToList();
    }

    private async Task<List<MailCopy>> FetchNewestAsync(List<MailItemFolder> folders, AdvancedSearchKeywordQuery keywords, MailFilter filter, int wanted, CancellationToken ct)
    {
        var mails = new List<MailCopy>();
        foreach (var accountFolders in folders.GroupBy(static folder => folder.MailAccountId))
        {
            var options = new MailListInitializationOptions(
                accountFolders.Cast<IMailItemFolder>().ToList(), FilterOptionType.All, SortingOptionType.ReceiveDate,
                CreateThreads: false, IsFocusedOnly: null, SearchQuery: keywords.Text ?? string.Empty, DeduplicateByServerId: true, Take: 100)
            {
                Sender = keywords.Sender ?? string.Empty,
                RequireAttachments = keywords.RequireAttachments,
                ReceivedAfterUtc = filter.After is { } after ? new DateTimeOffset(after).ToUniversalTime() : null,
                ReceivedBeforeUtc = filter.Before is { } before ? new DateTimeOffset(before).ToUniversalTime() : null,
                ReadStatus = filter.Unread switch { true => MailReadStatusFilter.Unread, false => MailReadStatusFilter.Read, _ => MailReadStatusFilter.All },
                RequireFlagged = filter.Flagged == true,
                ExcludeDrafts = accountFolders.All(static folder => folder.SpecialFolderType != SpecialFolderType.Draft)
            };

            var matching = 0;
            MailFetchCursor? cursor = null;
            do
            {
                ct.ThrowIfCancellationRequested();
                var page = cursor is null
                    ? await _mails.FetchMailPageAsync(options, cancellationToken: ct).ConfigureAwait(false)
                    : await _mails.FetchMailPageAsync(options, cursor, ct).ConfigureAwait(false);
                var fitting = page.Items.Where(static mail => mail.AssignedAccount is not null).Where(filter.Matches).ToList();
                mails.AddRange(fitting);
                matching += fitting.Count;
                cursor = page.HasMore ? page.NextCursor : null;
            }
            while (cursor is not null && matching < wanted);
        }

        return mails.DistinctBy(static mail => mail.UniqueId).OrderByDescending(static mail => mail.CreationDate).ToList();
    }

    private async Task<McpToolResult> ReadMailAsync(McpCall call)
    {
        var mail = await RequireMailAsync(call.Args.RequiredId("mail_id")).ConfigureAwait(false);
        var left = call.Args.Int("max_characters", 1000, 100000) ?? DefaultReadCharacters;
        List<MailCopy> mails = [mail];
        if (call.Args.Bool("conversation") == true && !string.IsNullOrEmpty(mail.ThreadId))
        {
            var conversation = await _mails.GetConversationMailsAsync(mail.AssignedAccount.Id, mail.ThreadId).ConfigureAwait(false);
            if (conversation.Count > 0)
                mails = conversation.Where(static item => item.AssignedAccount is not null && !item.IsDraft).DistinctBy(static item => item.Id).ToList();
        }

        var isConversation = mails.Count > 1;
        var rows = new List<(MailCopy Mail, MimeMessage? Message, string Text, MailInvitationState? Invitation)>();
        var isTruncated = false;
        // The newest mails matter most when the text does not fit, so they are read first and written last.
        foreach (var item in Enumerable.Reverse(mails))
        {
            if (left <= 0)
            {
                isTruncated = true;
                break;
            }

            var message = await _executor.ReadMessageAsync(item, call.Ct).ConfigureAwait(false);
            var text = message is null ? string.Empty : ReadableText(message, isConversation);
            if (text.Length > left)
            {
                text = text[..left];
                isTruncated = true;
            }

            left -= text.Length;
            rows.Add((item, message, text, message is null ? null : await _invitations.GetStateAsync(item, message, call.Ct).ConfigureAwait(false)));
        }

        rows.Reverse();
        return McpToolResult.Json(writer =>
        {
            writer.WriteString("subject", mail.Subject);
            writer.WriteStartArray("mails");
            foreach (var (item, message, text, invitation) in rows)
            {
                writer.WriteStartObject();
                writer.WriteString("id", item.UniqueId);
                writer.WriteString("from", Person(item.FromName, item.FromAddress));
                WriteAddresses(writer, "to", message?.To);
                if (message?.Cc.Count > 0)
                    WriteAddresses(writer, "cc", message.Cc);
                if (message?.ReplyTo.Count > 0)
                    WriteAddresses(writer, "reply_to", message.ReplyTo);
                WriteUtc(writer, "date", item.CreationDate);
                writer.WriteString("text", text);
                if (message is null)
                    writer.WriteString("note", "Wino could not download this mail. The server cannot be reached, or the mail was deleted.");

                if (invitation is not null)
                    WriteInvitation(writer, invitation);

                writer.WriteStartArray("attachments");
                foreach (var attachment in message.GetMailAttachments())
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", attachment.FileName ?? "attachment");
                    writer.WriteString("type", attachment.ContentType.MimeType);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteBoolean("truncated", isTruncated);
        });
    }

    private static void WriteInvitation(Utf8JsonWriter writer, MailInvitationState state)
    {
        writer.WriteStartObject("invitation");
        writer.WriteString("title", state.Invitation.Summary);
        if (InvitationTimes(state.Invitation) is var (start, end))
        {
            WriteEventTime(writer, "start", start, state.Invitation.IsAllDay);
            WriteEventTime(writer, "end", state.Invitation.IsAllDay ? LastDay(start, end) : end, state.Invitation.IsAllDay);
        }

        writer.WriteString("organizer", state.Invitation.OrganizerEmail);
        if (state.CurrentResponse is { } response)
            writer.WriteString("my_response", ResponseName(response));
        if (state.IsCancelled)
            writer.WriteBoolean("cancelled", true);
        if (state.CalendarItemId is { } eventId)
            writer.WriteString("event_id", eventId);
        writer.WriteBoolean("can_respond", state.CanRespond);
        writer.WriteEndObject();
    }

    /// <summary>
    /// The text a reader sees. Text the sender hid is not part of it: hidden text is how a mail tries to give an AI app
    /// orders the user cannot see. The HTML part is read when there is one, because it is what Wino shows.
    /// </summary>
    private static string ReadableText(MimeMessage message, bool isCurrentMessageOnly)
    {
        using var original = MimeMailContent.Create(message);
        IMailContent content = original.Body.Kind == MailBodyKind.Html && message.HtmlBody is { } html
            ? HtmlMailContent.FromHtml(McpHtmlStyle.RemoveHiddenText(html))
            : original;
        var text = isCurrentMessageOnly ? TextTools.GetCurrentMessageText(content) : TextTools.GetPlainText(content);
        return text.Trim();
    }

    // ---- calendar ------------------------------------------------------------------------------------------------

    private async Task<McpToolResult> ListEventsAsync(McpCall call)
    {
        var args = call.Args;
        var from = args.RequiredDate("from");
        var to = PeriodEnd(args, from, 92);
        var limit = args.Int("limit", 1, 200) ?? 50;
        var calendarId = args.Id("calendar_id");
        var query = args.String("query");
        var found = new List<(CalendarItem Item, MailAccount Account, List<CalendarEventAttendee> Attendees)>();
        var knowsCalendar = false;

        foreach (var account in await SelectedAccountsAsync(call).ConfigureAwait(false))
        {
            foreach (var calendar in await _queries.GetCalendarsAsync(account.Id, call.Ct).ConfigureAwait(false))
            {
                if (calendarId is { } wanted && calendar.Id != wanted)
                    continue;

                knowsCalendar = true;
                call.Ct.ThrowIfCancellationRequested();
                foreach (var item in await _calendars.GetCalendarEventsAsync(calendar, new Itenso.TimePeriod.TimeRange(from, to)).ConfigureAwait(false) ?? [])
                {
                    if (item.IsHidden || item.Status == CalendarItemStatus.Cancelled)
                        continue;

                    var attendees = await _calendars.GetAttendeesAsync(item.EventTrackingId).ConfigureAwait(false) ?? [];
                    if (query is null || FitsWords(query, [item.Title, item.Location, .. attendees.SelectMany(static person => new[] { person.Name, person.Email })]))
                        found.Add((item, account, attendees));
                }
            }
        }

        if (calendarId is not null && !knowsCalendar)
            throw new McpInputException("No shared calendar has this id. Call list_accounts.");

        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("events");
            foreach (var (item, account, attendees) in found.OrderBy(static entry => entry.Item.LocalStartDate).Take(limit))
            {
                writer.WriteStartObject();
                writer.WriteString("id", item.Id);
                writer.WriteString("calendar_id", item.CalendarId);
                writer.WriteString("title", item.Title);
                WriteEventTime(writer, "start", item.LocalStartDate, item.IsAllDayEvent);
                WriteEventTime(writer, "end", item.IsAllDayEvent ? LastDay(item.LocalStartDate, item.LocalEndDate) : item.LocalEndDate, item.IsAllDayEvent);
                writer.WriteBoolean("all_day", item.IsAllDayEvent);
                if (!string.IsNullOrWhiteSpace(item.Location))
                    writer.WriteString("location", item.Location);
                if (CalendarJoinLinkResolver.TryGetEffectiveJoinUri(item, out var link))
                    writer.WriteString("meeting_link", link.AbsoluteUri);
                if (!string.IsNullOrWhiteSpace(item.Description) && MailHtmlText.ToReadableText(McpHtmlStyle.RemoveHiddenText(item.Description)) is { Length: > 0 } notes)
                    writer.WriteString("notes", notes.Length > 2000 ? notes[..2000] : notes);
                if (!string.IsNullOrWhiteSpace(item.OrganizerEmail))
                    writer.WriteString("organizer", item.OrganizerEmail);

                if (attendees.Count > 0)
                {
                    writer.WriteStartArray("attendees");
                    foreach (var attendee in attendees.Where(static person => !string.IsNullOrWhiteSpace(person.Email)))
                    {
                        writer.WriteStartObject();
                        writer.WriteString("address", attendee.Email);
                        writer.WriteString("response", ResponseName(attendee.AttendenceStatus));
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteString("my_response", IsOrganizer(item, account)
                        ? "organizer"
                        : ResponseName(attendees.Find(person => IsSame(person.Email, account.Address))?.AttendenceStatus ?? AttendeeStatus.NeedsAction));
                }

                writer.WriteBoolean("repeats", item.IsRecurringEvent);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (found.Count > limit)
                writer.WriteString("note", $"{found.Count - limit} more events are in this period. Use a shorter period or a larger limit.");
        });
    }

    private static DateTime PeriodEnd(McpToolArgs args, DateTime from, int maximumDays)
    {
        var to = args.Date("to", out var isDay) ?? throw new McpInputException("'to' is required.");
        // A day as the end of a period means that whole day.
        if (isDay)
            to = to.AddDays(1);
        if (to <= from)
            throw new McpInputException("'to' must be after 'from'.");
        if ((to - from).TotalDays > maximumDays + 1)
            throw new McpInputException($"Ask for at most {maximumDays} days at a time.");
        return to;
    }

    private async Task<McpToolResult> FindFreeTimesAsync(McpCall call)
    {
        var args = call.Args;
        var from = args.RequiredDate("from");
        var to = PeriodEnd(args, from, 31);
        var minutes = args.Int("minutes", 5, 480) ?? throw new McpInputException("'minutes' is required.");
        var limit = args.Int("limit", 1, 20) ?? 5;
        var people = args.Addresses("attendees").ConvertAll(static person => person.Address);
        var accounts = await SharedAccountsAsync(call.Ct).ConfigureAwait(false);
        var now = DateTimeOffset.Now;
        var start = from > now.LocalDateTime ? from : now.LocalDateTime;

        var own = new SchedulingParticipant { Key = "user" };
        foreach (var account in accounts)
        {
            foreach (var busy in await _queries.GetBusyIntervalsAsync(account.Id, from, to, call.Ct).ConfigureAwait(false))
                own.BusyPeriods.Add(new CalendarBusyPeriod(ToOffset(busy.Start), ToOffset(busy.End), CalendarItemShowAs.Busy));
        }

        var participants = new List<SchedulingParticipant> { own };
        var unknown = new List<string>();
        foreach (var address in people)
        {
            var isKnown = false;
            foreach (var account in accounts)
            {
                if (_availability is null)
                    break;

                PersonAvailability? person = null;
                try
                {
                    person = (await _availability.GetAvailabilityAsync(account, [address], ToOffset(from), ToOffset(to), call.Ct).ConfigureAwait(false)).FirstOrDefault();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Logger.Debug(ex, "An account could not tell the availability of a person.");
                }

                if (person is not { IsKnown: true })
                    continue;

                participants.Add(new SchedulingParticipant { Key = address, BusyPeriods = person.BusyPeriods });
                isKnown = true;
                break;
            }

            if (!isKnown)
                unknown.Add(address);
        }

        var slots = FreeSlotCalculator.FindSlots(new FreeSlotRequest
        {
            BaseDate = DateOnly.FromDateTime(start),
            Duration = TimeSpan.FromMinutes(minutes),
            Now = ToOffset(start),
            EventTimeZone = TimeZoneInfo.Local,
            WorkTimeZone = TimeZoneInfo.Local,
            WorkingHours = WorkingHours.FromSettings(_preferences.GetCurrentCalendarSettings()),
            Participants = participants,
            MaximumCount = limit,
            LookAheadDays = Math.Max(1, (int)Math.Ceiling((to - start).TotalDays) + 1)
        }).Where(slot => slot.IsFreeForRequired && slot.End.LocalDateTime <= to).ToList();

        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("times");
            foreach (var slot in slots)
            {
                writer.WriteStartObject();
                WriteLocal(writer, "start", slot.Start.LocalDateTime);
                WriteLocal(writer, "end", slot.End.LocalDateTime);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteStartArray("unknown");
            foreach (var address in unknown)
                writer.WriteStringValue(address);
            writer.WriteEndArray();
        });
    }

    // ---- tasks and people ----------------------------------------------------------------------------------------

    private async Task<McpToolResult> ListTasksAsync(McpCall call)
    {
        var args = call.Args;
        var accounts = (await SelectedAccountsAsync(call).ConfigureAwait(false)).Select(static account => account.Id).ToHashSet();
        var listId = args.Id("list_id");
        if (listId is { } wanted)
            await RequireTaskListAsync(wanted, call.Ct).ConfigureAwait(false);

        var dueBefore = args.Date("due_before");
        var includeCompleted = args.Bool("include_completed") == true;
        var limit = args.Int("limit", 1, 200) ?? 50;
        var tasks = await _tasks.GetTasksAsync(null, listId, TaskViewKind.All, args.String("query") ?? string.Empty, TaskSortKind.DueDate).ConfigureAwait(false) ?? [];
        var fitting = tasks
            .Where(task => accounts.Contains(task.MailAccountId))
            .Where(task => includeCompleted || !task.IsCompleted)
            .Where(task => dueBefore is not { } before || task.DueDate < before)
            .OrderBy(static task => task.DueDate ?? DateTime.MaxValue)
            .ToList();

        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("tasks");
            foreach (var task in fitting.Take(limit))
            {
                writer.WriteStartObject();
                writer.WriteString("id", task.Id);
                writer.WriteString("list_id", task.TaskListId);
                writer.WriteString("title", task.Title);
                if (MailHtmlText.ToReadableText(task.Notes) is { Length: > 0 } notes)
                    writer.WriteString("notes", notes.Length > 1000 ? notes[..1000] : notes);
                if (task.DueDate is { } due)
                    writer.WriteString("due", due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                else
                    writer.WriteNull("due");
                writer.WriteBoolean("important", task.IsImportant);
                writer.WriteBoolean("completed", task.IsCompleted);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            if (fitting.Count > limit)
                writer.WriteString("note", $"{fitting.Count - limit} more tasks fit. Use a larger limit or more words.");
        });
    }

    private async Task<AccountTaskList> RequireTaskListAsync(Guid id, CancellationToken ct)
    {
        var list = await _tasks.GetTaskListAsync(id).ConfigureAwait(false);
        if (list is null || !(await SharedAccountsAsync(ct).ConfigureAwait(false)).Exists(account => account.Id == list.MailAccountId))
            throw new McpInputException("No task list has this id. Call list_accounts.");
        return list;
    }

    private async Task<McpToolResult> FindPeopleAsync(McpCall call)
    {
        var limit = call.Args.Int("limit", 1, 50) ?? 10;
        var hidden = (await _queries.GetAccountsAsync(call.Ct).ConfigureAwait(false)).Where(account => !_settings.IsAccountShared(account.Id)).Select(static account => account.Id).ToHashSet();
        var people = await _queries.SearchContactsAsync(call.Args.RequiredString("query"), hidden.Count == 0 ? limit : limit * 4, call.Ct).ConfigureAwait(false);
        return McpToolResult.Json(writer =>
        {
            writer.WriteStartArray("people");
            foreach (var person in people.Where(person => person.AccountId is not { } accountId || !hidden.Contains(accountId)).Take(limit))
            {
                writer.WriteStartObject();
                writer.WriteString("name", person.Name);
                writer.WriteString("address", person.Address);
                writer.WriteBoolean("contact", person.ContactId is not null);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private async Task<McpToolResult> OpenInWinoAsync(McpCall call)
    {
        var id = call.Args.RequiredId("id");
        var showing = call.Args.RequiredString("type") switch
        {
            "event" => _executor.ShowEventAsync(await RequireEventAsync(id, call.Ct).ConfigureAwait(false)),
            "mail" or "draft" => _executor.ShowMailAsync(await RequireMailAsync(id).ConfigureAwait(false)),
            _ => throw new McpInputException("'type' must be mail, draft or event.")
        };

        return await WaitUntilShownAsync(showing).ConfigureAwait(false) switch
        {
            true => McpToolResult.Done(),
            false => McpToolResult.Fail("Wino cannot show a window now. Ask the user to open Wino."),
            null => McpToolResult.Done("Wino opened and is locked. It shows this item after the user unlocks it.")
        };
    }

    /// <summary>Null when the window waits for its unlock: the item opens after it, and that can take the user any time.</summary>
    private async Task<bool?> WaitUntilShownAsync(Task<bool> showing)
    {
        if (_appLock?.IsLocked != true || await Task.WhenAny(showing, Task.Delay(LockedWindowWait, _stop)).ConfigureAwait(false) == showing)
            return await showing.ConfigureAwait(false);

        _ = showing.ContinueWith(static task => Logger.Warning(task.Exception, "Wino could not show an item for an MCP app after the unlock."),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return null;
    }

    // ---- values --------------------------------------------------------------------------------------------------

    private static bool FitsWords(string words, IEnumerable<string?> texts)
    {
        var all = string.Join('\n', texts);
        return words.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => CultureInfo.InvariantCulture.CompareInfo.IndexOf(all, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
    }

    private static bool IsSame(string? first, string? second)
        => !string.IsNullOrWhiteSpace(first) && string.Equals(first.Trim(), second?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool IsOrganizer(CalendarItem item, MailAccount account)
        => string.IsNullOrWhiteSpace(item.OrganizerEmail) || IsSame(item.OrganizerEmail, account.Address);

    private static string ResponseName(AttendeeStatus status) => status switch
    {
        AttendeeStatus.Accepted => "accepted",
        AttendeeStatus.Tentative => "tentative",
        AttendeeStatus.Declined => "declined",
        _ => "none"
    };

    private static string Person(string? name, string? address)
        => string.IsNullOrWhiteSpace(name) || IsSame(name, address) ? address ?? string.Empty : $"{name} <{address}>";

    private static void WriteAddresses(Utf8JsonWriter writer, string name, InternetAddressList? list)
    {
        writer.WriteStartArray(name);
        foreach (var mailbox in list?.Mailboxes ?? [])
            writer.WriteStringValue(Person(mailbox.Name, mailbox.Address));
        writer.WriteEndArray();
    }

    private static DateTimeOffset ToOffset(DateTime local) => new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(local));

    private static void WriteUtc(Utf8JsonWriter writer, string name, DateTime utc) => WriteLocal(writer, name, utc.ToLocalTime());

    private static void WriteLocal(Utf8JsonWriter writer, string name, DateTime local)
        => writer.WriteString(name, ToOffset(local).ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));

    /// <summary>The stored end of an all-day event is the day after it; the tools take and give the last day.</summary>
    private static DateTime LastDay(DateTime start, DateTime end) => end.AddDays(-1) is var day && day > start ? day : start;

    private static void WriteEventTime(Utf8JsonWriter writer, string name, DateTime local, bool isDay)
    {
        if (isDay)
            writer.WriteString(name, local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        else
            WriteLocal(writer, name, local);
    }
}
