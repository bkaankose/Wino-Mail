#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Agent.Runtime.Plan;
using Wino.Agent.Runtime.Ports;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Services.Agents;

internal sealed partial class AgentMcpTools
{
    private const int DefaultBodyCharacters = 20000;

    private IEnumerable<McpTool> ReadTools() =>
    [
        new("list_accounts", "List accounts",
            "The user's accounts in Wino with their ids, addresses and providers.",
            """{"type":"object","properties":{},"additionalProperties":false}""",
            McpToolLevel.Read, false, ListAccountsAsync),

        new("list_folders", "List folders",
            "The mail folders of one account, with ids, names and their role (inbox, sent, drafts, archive, deleted, junk, other).",
            """{"type":"object","properties":{"account_id":{"type":"string","description":"An id from list_accounts."}},"required":["account_id"],"additionalProperties":false}""",
            McpToolLevel.Read, false, ListFoldersAsync),

        new("search_mail", "Search mail",
            "Finds mails stored on this device, newest first. Without folder_id it searches every folder except drafts, deleted items and junk. Drafts come back with drafts_only or the Drafts folder's id. Returns ids, senders, subjects, dates, state and a short preview.",
            """
            {"type":"object","properties":{
              "account_id":{"type":"string","description":"Limit to one account; all accounts when left out."},
              "folder_id":{"type":"string","description":"Limit to one folder from list_folders."},
              "text":{"type":"string","description":"Words to find in the subject, sender or preview."},
              "from":{"type":"string","description":"A sender address, a domain such as @example.com, or words of the sender's name."},
              "unread_only":{"type":"boolean"},
              "flagged_only":{"type":"boolean"},
              "with_attachments_only":{"type":"boolean"},
              "drafts_only":{"type":"boolean","description":"Only drafts, from the Drafts folders."},
              "since":{"type":"string","description":"ISO 8601 date or date and time."},
              "until":{"type":"string","description":"ISO 8601 date or date and time."},
              "limit":{"type":"integer","minimum":1,"maximum":100,"default":20}},
             "additionalProperties":false}
            """,
            McpToolLevel.Read, false, SearchMailAsync),

        new("read_mail", "Read mail",
            "One mail with its headers, its text and the names of its attachments. Downloads the mail first when only its headers are on the device.",
            """{"type":"object","properties":{"mail_id":{"type":"string","description":"An id from search_mail."},"max_characters":{"type":"integer","minimum":500,"maximum":200000,"default":20000}},"required":["mail_id"],"additionalProperties":false}""",
            McpToolLevel.Read, false, ReadMailAsync),

        new("list_events", "List events",
            "Calendar events between two dates (the last week and the next 60 days when left out).",
            """{"type":"object","properties":{"account_id":{"type":"string"},"from":{"type":"string","description":"ISO 8601."},"to":{"type":"string","description":"ISO 8601."},"text":{"type":"string","description":"Words in the event title."},"limit":{"type":"integer","minimum":1,"maximum":200,"default":50}},"additionalProperties":false}""",
            McpToolLevel.Read, false, ListEventsAsync),

        new("get_busy_times", "Get busy times",
            "The times the user is busy across their calendars, to find a free slot.",
            """{"type":"object","properties":{"account_id":{"type":"string"},"from":{"type":"string","description":"ISO 8601."},"to":{"type":"string","description":"ISO 8601."}},"required":["from","to"],"additionalProperties":false}""",
            McpToolLevel.Read, false, GetBusyTimesAsync),

        new("list_tasks", "List tasks",
            "To Do tasks, soonest due first.",
            """{"type":"object","properties":{"account_id":{"type":"string"},"text":{"type":"string","description":"Words in the task title."},"include_completed":{"type":"boolean","default":false},"limit":{"type":"integer","minimum":1,"maximum":200,"default":50}},"additionalProperties":false}""",
            McpToolLevel.Read, false, ListTasksAsync),

        new("search_contacts", "Search contacts",
            "Contacts and people the user mails, by name or address; frequent correspondents first.",
            """{"type":"object","properties":{"query":{"type":"string","description":"Name or address words; the user's top correspondents when left out."},"limit":{"type":"integer","minimum":1,"maximum":100,"default":20}},"additionalProperties":false}""",
            McpToolLevel.Read, false, SearchContactsAsync),
    ];

    private async Task<McpToolResult> ListAccountsAsync(ToolArgs args, CancellationToken ct)
    {
        var accounts = await _queries.GetAccountsAsync(ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var account in accounts)
            {
                writer.WriteStartObject();
                writer.WriteString("id", account.Id);
                writer.WriteString("name", account.Name);
                writer.WriteString("address", account.Address);
                writer.WriteString("provider", account.ProviderType.ToString());
                writer.WriteBoolean("mail", account.IsMailAccessGranted);
                writer.WriteBoolean("calendar", account.IsCalendarAccessGranted && account.IsCalendarAccessEnabled);
                writer.WriteBoolean("tasks", account.IsTaskAccessGranted && account.IsTaskAccessEnabled);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private async Task<McpToolResult> ListFoldersAsync(ToolArgs args, CancellationToken ct)
    {
        var accountId = args.RequiredId("account_id");
        await RequireAccountAsync(accountId, ct).ConfigureAwait(false);
        var folders = await _queries.GetFoldersAsync(accountId, ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var folder in folders.Where(static folder => !folder.IsHidden && !folder.IsContainer))
            {
                writer.WriteStartObject();
                writer.WriteString("id", folder.Id);
                writer.WriteString("name", string.IsNullOrWhiteSpace(folder.DisplayName) ? folder.FolderName : folder.DisplayName);
                writer.WriteString("role", Role(folder.SpecialFolderType));
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private async Task<bool> IsDraftsFolderAsync(Guid folderId, CancellationToken ct)
    {
        foreach (var account in await _queries.GetAccountsAsync(ct).ConfigureAwait(false))
        {
            if ((await _queries.GetFoldersAsync(account.Id, ct).ConfigureAwait(false)).FirstOrDefault(f => f.Id == folderId) is { } folder)
                return folder.SpecialFolderType == SpecialFolderType.Draft;
        }

        return false;
    }

    private async Task<McpToolResult> SearchMailAsync(ToolArgs args, CancellationToken ct)
    {
        var accountId = args.Id("account_id");
        if (accountId is Guid one)
            await RequireAccountAsync(one, ct).ConfigureAwait(false);

        var folderId = args.Id("folder_id");
        var from = args.String("from");
        var flags = MailStateFlags.Any;
        if (args.Bool("unread_only")) flags |= MailStateFlags.Unread;
        if (args.Bool("flagged_only")) flags |= MailStateFlags.Flagged;
        if (args.Bool("with_attachments_only")) flags |= MailStateFlags.HasAttachments;
        if (args.Bool("drafts_only") || (folderId is Guid wanted && await IsDraftsFolderAsync(wanted, ct).ConfigureAwait(false)))
            flags |= MailStateFlags.Draft;

        var query = MailQuery.Empty with
        {
            FolderIds = folderId is Guid folder ? [folder] : [],
            AllFolders = folderId is null,
            SenderAddresses = from is not null && from.Contains('@') && !from.StartsWith('@') ? [from] : [],
            SenderDomains = from is not null && from.StartsWith('@') ? [from[1..]] : [],
            SenderWords = from is not null && !from.Contains('@') ? from : null,
            Text = args.String("text"),
            Flags = flags,
            From = args.Date("since"),
            To = args.Date("until"),
            Limit = args.Int("limit", 20, 1, 100),
        };

        var mails = await _executor.FindMailsAsync(accountId, query, ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var mail in mails)
                WriteMailRow(writer, mail);
            writer.WriteEndArray();
        });
    }

    private async Task<McpToolResult> ReadMailAsync(ToolArgs args, CancellationToken ct)
    {
        var mail = await RequireMailAsync(args.RequiredId("mail_id")).ConfigureAwait(false);
        var limit = args.Int("max_characters", DefaultBodyCharacters, 500, 200000);
        var message = await _executor.ReadMessageAsync(mail, ct).ConfigureAwait(false);

        return Json(writer =>
        {
            writer.WriteStartObject();
            WriteMailFields(writer, mail);
            if (message is null)
            {
                writer.WriteNull("body");
                writer.WriteString("note", "Wino could not download this mail's content. The server may be unreachable or the mail deleted.");
            }
            else
            {
                WriteAddresses(writer, "to", message.To);
                WriteAddresses(writer, "cc", message.Cc);
                WriteAddresses(writer, "reply_to", message.ReplyTo);
                var body = BodyText(message);
                writer.WriteString("body", body.Length > limit ? body[..limit] : body);
                writer.WriteBoolean("body_truncated", body.Length > limit);
                writer.WriteStartArray("attachments");
                foreach (var attachment in message.Attachments.OfType<MimePart>())
                {
                    writer.WriteStartObject();
                    writer.WriteString("name", attachment.FileName ?? attachment.ContentType.Name ?? "attachment");
                    writer.WriteString("type", attachment.ContentType.MimeType);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        });
    }

    private async Task<McpToolResult> ListEventsAsync(ToolArgs args, CancellationToken ct)
    {
        var query = EventQuery.Empty with
        {
            TitleWords = args.String("text"),
            From = args.Date("from"),
            To = args.Date("to"),
        };
        var events = await _queries.FindEventsAsync(args.Id("account_id"), query, args.Int("limit", 50, 1, 200), ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var item in events)
            {
                writer.WriteStartObject();
                writer.WriteString("id", item.Id);
                writer.WriteString("account_id", item.AccountId);
                writer.WriteString("calendar_id", item.CalendarId);
                writer.WriteString("title", item.Title);
                WriteDate(writer, "start", item.Start);
                WriteDate(writer, "end", item.End);
                writer.WriteBoolean("all_day", item.AllDay);
                writer.WriteBoolean("organizer_is_user", item.IsOrganizer);
                writer.WriteNumber("attendees", item.AttendeeCount);
                writer.WriteBoolean("recurring", item.Recurring);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private async Task<McpToolResult> GetBusyTimesAsync(ToolArgs args, CancellationToken ct)
    {
        var from = args.Date("from") ?? throw new McpToolArgumentException("'from' is required.");
        var to = args.Date("to") ?? throw new McpToolArgumentException("'to' is required.");
        if (to <= from)
            throw new McpToolArgumentException("'to' must be after 'from'.");
        if ((to - from).TotalDays > 62)
            throw new McpToolArgumentException("Ask for at most two months at a time.");

        var busy = await _queries.GetBusyIntervalsAsync(args.Id("account_id"), from, to, ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var (start, end) in Merge(busy))
            {
                writer.WriteStartObject();
                WriteDate(writer, "start", start);
                WriteDate(writer, "end", end);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private static List<(DateTime Start, DateTime End)> Merge(IReadOnlyList<AgentBusyInterval> busy)
    {
        var merged = new List<(DateTime Start, DateTime End)>();
        foreach (var interval in busy.OrderBy(static b => b.Start))
        {
            if (merged.Count > 0 && interval.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, interval.End > merged[^1].End ? interval.End : merged[^1].End);
            else
                merged.Add((interval.Start, interval.End));
        }

        return merged;
    }

    private async Task<McpToolResult> ListTasksAsync(ToolArgs args, CancellationToken ct)
    {
        var query = TaskQuery.Empty with
        {
            TitleWords = args.String("text"),
            IncludeCompleted = args.Bool("include_completed"),
        };
        var tasks = await _queries.FindTasksAsync(args.Id("account_id"), query, args.Int("limit", 50, 1, 200), ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var task in tasks)
            {
                writer.WriteStartObject();
                writer.WriteString("id", task.Id);
                writer.WriteString("account_id", task.AccountId);
                writer.WriteString("list_id", task.ListId);
                writer.WriteString("title", task.Title);
                WriteDate(writer, "due", task.Due);
                writer.WriteBoolean("completed", task.Completed);
                writer.WriteBoolean("important", task.Important);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private async Task<McpToolResult> SearchContactsAsync(ToolArgs args, CancellationToken ct)
    {
        var contacts = await _queries.SearchContactsAsync(args.String("query") ?? string.Empty, args.Int("limit", 20, 1, 100), ct).ConfigureAwait(false);
        return Json(writer =>
        {
            writer.WriteStartArray();
            foreach (var contact in contacts)
            {
                writer.WriteStartObject();
                writer.WriteString("address", contact.Address);
                writer.WriteString("name", contact.Name);
                writer.WriteBoolean("frequent", contact.IsTopCorrespondent);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
    }

    private async Task RequireAccountAsync(Guid accountId, CancellationToken ct)
    {
        var accounts = await _queries.GetAccountsAsync(ct).ConfigureAwait(false);
        if (accounts.All(account => account.Id != accountId))
            throw new McpToolArgumentException("No account has this id. Use list_accounts.");
    }

    private async Task<MailCopy> RequireMailAsync(Guid uniqueId)
        => await _mail.GetSingleMailItemAsync(uniqueId).ConfigureAwait(false) is { AssignedAccount: not null } mail
            ? mail
            : throw new McpToolArgumentException("No mail has this id. Use search_mail.");

    private static void WriteMailRow(Utf8JsonWriter writer, MailCopy mail)
    {
        writer.WriteStartObject();
        WriteMailFields(writer, mail);
        writer.WriteString("preview", mail.PreviewText);
        writer.WriteEndObject();
    }

    private static void WriteMailFields(Utf8JsonWriter writer, MailCopy mail)
    {
        writer.WriteString("id", mail.UniqueId);
        writer.WriteString("account_id", mail.AssignedAccount?.Id.ToString());
        writer.WriteString("folder_id", mail.FolderId);
        writer.WriteString("folder", mail.AssignedFolder is { } folder ? (string.IsNullOrWhiteSpace(folder.DisplayName) ? folder.FolderName : folder.DisplayName) : null);
        writer.WriteString("thread_id", mail.ThreadId);
        writer.WriteString("from_name", mail.FromName);
        writer.WriteString("from_address", mail.FromAddress);
        writer.WriteString("subject", mail.Subject);
        WriteDate(writer, "date", mail.CreationDate);
        writer.WriteBoolean("read", mail.IsRead);
        writer.WriteBoolean("flagged", mail.IsFlagged);
        writer.WriteBoolean("pinned", mail.IsPinned);
        writer.WriteBoolean("draft", mail.IsDraft);
        writer.WriteBoolean("has_attachments", mail.HasAttachments);
    }

    private static void WriteAddresses(Utf8JsonWriter writer, string name, InternetAddressList list)
    {
        writer.WriteStartArray(name);
        foreach (var mailbox in list.Mailboxes)
        {
            writer.WriteStartObject();
            writer.WriteString("address", mailbox.Address);
            if (!string.IsNullOrWhiteSpace(mailbox.Name))
                writer.WriteString("name", mailbox.Name);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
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

    /// <summary>The plain-text part when the sender wrote one, else the HTML part reduced to its text.</summary>
    internal static string BodyText(MimeMessage message)
    {
        if (!string.IsNullOrWhiteSpace(message.TextBody))
            return message.TextBody.Trim();

        if (string.IsNullOrWhiteSpace(message.HtmlBody))
            return string.Empty;

        var html = HiddenBlocks().Replace(message.HtmlBody, " ");
        html = LineBreaks().Replace(html, "\n");
        html = Tags().Replace(html, string.Empty);
        var text = WebUtility.HtmlDecode(html).Replace(' ', ' ');
        var lines = text.Split('\n').Select(static line => Spaces().Replace(line, " ").Trim());

        var builder = new StringBuilder();
        var blank = 0;
        foreach (var line in lines)
        {
            if (line.Length == 0)
            {
                if (++blank > 1 || builder.Length == 0)
                    continue;
            }
            else
                blank = 0;
            builder.Append(line).Append('\n');
        }

        return builder.ToString().Trim();
    }

    [GeneratedRegex(@"<(script|style|head|title)\b[^>]*>.*?</\1\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HiddenBlocks();

    [GeneratedRegex(@"<\s*(br|/p|/div|/li|/tr|/h[1-6]|/blockquote|/table)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"[ \t\r\f\v]+")]
    private static partial Regex Spaces();
}
