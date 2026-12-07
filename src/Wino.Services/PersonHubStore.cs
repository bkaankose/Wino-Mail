#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.PersonHub;

namespace Wino.Services;

public sealed class PersonHubStore : BaseDatabaseService, IPersonHubStore
{
    public PersonHubStore(IDatabaseService databaseService, IMessenger messenger) : base(databaseService, messenger)
    {
    }

    public async Task<List<PersonHubMessage>> GetMessagesAsync(IReadOnlyCollection<string> addresses, int limit, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeAddresses(addresses);

        if (normalized.Count == 0 || limit <= 0)
            return [];

        var rows = new List<MessageRow>();

        foreach (var chunk in SqliteVariableLimit.Batch(normalized, parametersPerItem: 2, fixedParameters: 3))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var placeholders = Placeholders(chunk.Length);
            var parameters = new List<object>(chunk.Length * 2 + 3);
            parameters.AddRange(chunk);
            parameters.Add((int)SpecialFolderType.Deleted);
            parameters.Add((int)SpecialFolderType.Junk);
            parameters.AddRange(chunk);
            parameters.Add(limit * 3);

            rows.AddRange(await Connection.QueryAsync<MessageRow>(
                $"""
                 WITH person AS (
                   SELECT DISTINCT p.ThreadId AS ThreadId, pf.MailAccountId AS AccountId
                   FROM MailCopy p JOIN MailItemFolder pf ON pf.Id = p.FolderId
                   WHERE p.FromAddress COLLATE NOCASE IN ({placeholders}) AND p.ThreadId IS NOT NULL AND p.ThreadId <> ''
                     AND p.IsDraft = 0 AND pf.SpecialFolderType NOT IN ({(int)SpecialFolderType.Deleted}, {(int)SpecialFolderType.Junk}))
                 SELECT m.UniqueId, m.Id, m.FolderId, m.FileId, m.ThreadId, m.Subject, m.PreviewText, m.FromName, m.FromAddress,
                        m.CreationDate, m.IsRead, m.HasAttachments, f.MailAccountId AS AccountId, f.SpecialFolderType,
                        s.AttachmentCount AS IndexedAttachmentCount
                 FROM MailCopy m
                 JOIN MailItemFolder f ON f.Id = m.FolderId
                 LEFT JOIN MailAttachmentIndexState s ON s.FileId = m.FileId
                 WHERE m.IsDraft = 0 AND f.SpecialFolderType NOT IN (?, ?)
                   AND m.UniqueId IN (
                         SELECT p2.UniqueId FROM MailCopy p2 WHERE p2.FromAddress COLLATE NOCASE IN ({placeholders})
                         UNION
                         SELECT m2.UniqueId FROM person t
                           JOIN MailCopy m2 ON m2.ThreadId = t.ThreadId
                           JOIN MailItemFolder f2 ON f2.Id = m2.FolderId AND f2.MailAccountId = t.AccountId)
                 ORDER BY m.CreationDate DESC LIMIT ?;
                 """,
                parameters.ToArray()).ConfigureAwait(false));
        }

        var personAddresses = new HashSet<string>(normalized, StringComparer.OrdinalIgnoreCase);

        // A message stored in several folders (labels, a copy in Sent) is listed once, from the folder a reader expects.
        return rows
            .GroupBy(row => (row.AccountId, Key: string.IsNullOrEmpty(row.Id) ? row.UniqueId.ToString() : row.Id))
            .Select(group => group.OrderBy(row => FolderRank(row.SpecialFolderType)).ThenByDescending(row => row.CreationDate).First())
            .OrderByDescending(row => row.CreationDate)
            .Take(limit)
            .Select(row => new PersonHubMessage(
                row.UniqueId,
                row.AccountId,
                string.Empty,
                row.FolderId,
                row.FileId,
                row.ThreadId ?? string.Empty,
                row.Subject ?? string.Empty,
                row.PreviewText ?? string.Empty,
                row.FromName ?? string.Empty,
                row.FromAddress ?? string.Empty,
                row.CreationDate.AsStoredUtc(),
                row.IsRead,
                row.IndexedAttachmentCount is int count ? count > 0 : row.HasAttachments,
                row.FromAddress != null && personAddresses.Contains(row.FromAddress.Trim())))
            .ToList();
    }

    public async Task<List<PersonHubFile>> GetIndexedFilesAsync(IReadOnlyCollection<string> addresses, int limit, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeAddresses(addresses);

        if (normalized.Count == 0 || limit <= 0)
            return [];

        var rows = new List<FileRow>();

        foreach (var chunk in SqliteVariableLimit.Batch(normalized, fixedParameters: 3))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var parameters = new List<object>(chunk.Length + 3)
            {
                (int)SpecialFolderType.Deleted,
                (int)SpecialFolderType.Junk
            };
            parameters.AddRange(chunk);
            parameters.Add(limit);

            // GROUP BY collapses the copies of one message that share its file id (labels, folders).
            rows.AddRange(await Connection.QueryAsync<FileRow>(
                $"""
                 SELECT a.Id AS AttachmentId, a.AccountId, a.FileId, a.PartIndex, a.FileName, a.ContentType, a.Size,
                        m.UniqueId AS MailUniqueId, m.Subject AS MailSubject, MAX(m.CreationDate) AS MailDate
                 FROM MailCopy m
                 JOIN MailItemFolder f ON f.Id = m.FolderId
                 JOIN MailAttachment a ON a.AccountId = f.MailAccountId AND a.FileId = m.FileId
                 WHERE a.IsInline = 0 AND m.IsDraft = 0 AND f.SpecialFolderType NOT IN (?, ?)
                   AND m.FromAddress COLLATE NOCASE IN ({Placeholders(chunk.Length)})
                 GROUP BY a.Id ORDER BY MailDate DESC LIMIT ?;
                 """,
                parameters.ToArray()).ConfigureAwait(false));
        }

        return rows
            .GroupBy(row => row.AttachmentId)
            .Select(group => group.OrderByDescending(row => row.MailDate).First())
            .OrderByDescending(row => row.MailDate)
            .ThenBy(row => row.PartIndex)
            .Take(limit)
            .Select(row => new PersonHubFile(
                row.AttachmentId,
                row.AccountId,
                string.Empty,
                row.FileId,
                row.PartIndex,
                row.FileName ?? string.Empty,
                row.ContentType ?? string.Empty,
                row.Size,
                row.MailUniqueId,
                row.MailSubject ?? string.Empty,
                row.MailDate.AsStoredUtc()))
            .ToList();
    }

    public async Task<List<PersonHubIndexCandidate>> GetUnindexedMailsAsync(IReadOnlyCollection<string> addresses, int parserVersion, bool withAttachmentsOnly, int limit, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeAddresses(addresses);

        if (normalized.Count == 0 || limit <= 0)
            return [];

        var rows = new List<CandidateRow>();

        foreach (var chunk in SqliteVariableLimit.Batch(normalized, fixedParameters: 4))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var parameters = new List<object>(chunk.Length + 4)
            {
                (int)SpecialFolderType.Deleted,
                (int)SpecialFolderType.Junk
            };
            parameters.AddRange(chunk);
            parameters.Add(parserVersion);
            parameters.Add(limit);

            // Without withAttachmentsOnly a cached message is parsed locally even when the server's flag missed it.
            rows.AddRange(await Connection.QueryAsync<CandidateRow>(
                $"""
                 SELECT MAX(m.UniqueId) AS MailUniqueId, f.MailAccountId AS AccountId, m.FileId,
                        MAX(m.HasAttachments) AS HasAttachments, MAX(m.CreationDate) AS CreationDate
                 FROM MailCopy m
                 JOIN MailItemFolder f ON f.Id = m.FolderId
                 LEFT JOIN MailAttachmentIndexState s ON s.FileId = m.FileId
                 WHERE m.IsDraft = 0 AND f.SpecialFolderType NOT IN (?, ?)
                   AND m.FromAddress COLLATE NOCASE IN ({Placeholders(chunk.Length)})
                   AND (s.FileId IS NULL OR s.ParserVersion NOT IN (?, 0)){(withAttachmentsOnly ? " AND m.HasAttachments = 1" : string.Empty)}
                 GROUP BY f.MailAccountId, m.FileId ORDER BY CreationDate DESC LIMIT ?;
                 """,
                parameters.ToArray()).ConfigureAwait(false));
        }

        return rows
            .GroupBy(row => (row.AccountId, row.FileId))
            .Select(group => group.OrderByDescending(row => row.CreationDate).First())
            .OrderByDescending(row => row.CreationDate)
            .Take(limit)
            .Select(row => new PersonHubIndexCandidate(row.MailUniqueId, row.AccountId, row.FileId, row.HasAttachments, row.CreationDate.AsStoredUtc()))
            .ToList();
    }

    public async Task<List<PersonHubMeeting>> GetMeetingsAsync(IReadOnlyCollection<string> addresses, DateTime fromUtc, DateTime toUtc, int limit, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeAddresses(addresses);

        if (normalized.Count == 0 || limit <= 0)
            return [];

        var items = new List<CalendarItem>();

        foreach (var chunk in SqliteVariableLimit.Batch(normalized, parametersPerItem: 2, fixedParameters: 3))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var placeholders = Placeholders(chunk.Length);
            var parameters = new List<object>(chunk.Length * 2 + 3);
            parameters.AddRange(chunk);
            parameters.AddRange(chunk);
            parameters.Add(fromUtc);
            parameters.Add(toUtc);
            parameters.Add(limit);

            // Series masters are skipped; their occurrences carry the dates. StartDate is stored in the event's
            // time zone, so the window edges are off by up to a day, which a half-year window does not notice.
            items.AddRange(await Connection.QueryAsync<CalendarItem>(
                $"""
                 WITH hit AS (
                   SELECT a.CalendarItemId AS Id FROM CalendarEventAttendee a WHERE a.Email COLLATE NOCASE IN ({placeholders})
                   UNION SELECT o.Id FROM CalendarItem o WHERE o.OrganizerEmail COLLATE NOCASE IN ({placeholders}))
                 SELECT c.*
                 FROM CalendarItem c JOIN AccountCalendar cal ON cal.Id = c.CalendarId
                 WHERE c.IsHidden = 0
                   AND (c.Recurrence IS NULL OR c.Recurrence = '' OR c.RecurringCalendarItemId IS NOT NULL)
                   AND (c.Id IN (SELECT Id FROM hit) OR c.RecurringCalendarItemId IN (SELECT Id FROM hit))
                   AND c.StartDate BETWEEN ? AND ?
                 ORDER BY c.StartDate DESC LIMIT ?;
                 """,
                parameters.ToArray()).ConfigureAwait(false));
        }

        if (items.Count == 0)
            return [];

        var calendars = (await Connection.Table<AccountCalendar>().ToListAsync().ConfigureAwait(false))
            .ToDictionary(calendar => calendar.Id);
        var personAddresses = new HashSet<string>(normalized, StringComparer.OrdinalIgnoreCase);
        var now = DateTime.Now;
        var meetings = new List<PersonHubMeeting>();

        foreach (var item in items.DistinctBy(item => item.Id))
        {
            if (!calendars.TryGetValue(item.CalendarId, out var calendar))
                continue;

            var localStart = item.LocalStartDate;
            var localEnd = item.LocalEndDate;

            meetings.Add(new PersonHubMeeting(
                item.Id,
                calendar.AccountId,
                calendar.Name ?? string.Empty,
                item.Title ?? string.Empty,
                item.Location ?? string.Empty,
                localStart,
                localEnd,
                item.IsAllDayEvent,
                item.OrganizerEmail != null && personAddresses.Contains(item.OrganizerEmail.Trim()),
                localEnd >= now));
        }

        return meetings
            .OrderByDescending(meeting => meeting.LocalStart)
            .Take(limit)
            .ToList();
    }

    private static List<string> NormalizeAddresses(IReadOnlyCollection<string> addresses)
        => addresses == null
            ? []
            : addresses
                .Where(address => !string.IsNullOrWhiteSpace(address))
                .Select(address => address.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

    private static string Placeholders(int count) => string.Join(",", Enumerable.Repeat("?", count));

    private static int FolderRank(SpecialFolderType folderType) => folderType switch
    {
        SpecialFolderType.Inbox => 0,
        SpecialFolderType.Sent => 1,
        _ => 2
    };

    private sealed class MessageRow
    {
        public Guid UniqueId { get; set; }
        public string? Id { get; set; }
        public Guid FolderId { get; set; }
        public Guid FileId { get; set; }
        public string? ThreadId { get; set; }
        public string? Subject { get; set; }
        public string? PreviewText { get; set; }
        public string? FromName { get; set; }
        public string? FromAddress { get; set; }
        public DateTime CreationDate { get; set; }
        public bool IsRead { get; set; }
        public bool HasAttachments { get; set; }
        public Guid AccountId { get; set; }
        public SpecialFolderType SpecialFolderType { get; set; }
        public int? IndexedAttachmentCount { get; set; }
    }

    private sealed class FileRow
    {
        public Guid AttachmentId { get; set; }
        public Guid AccountId { get; set; }
        public Guid FileId { get; set; }
        public int PartIndex { get; set; }
        public string? FileName { get; set; }
        public string? ContentType { get; set; }
        public long Size { get; set; }
        public Guid MailUniqueId { get; set; }
        public string? MailSubject { get; set; }
        public DateTime MailDate { get; set; }
    }

    private sealed class CandidateRow
    {
        public Guid MailUniqueId { get; set; }
        public Guid AccountId { get; set; }
        public Guid FileId { get; set; }
        public bool HasAttachments { get; set; }
        public DateTime CreationDate { get; set; }
    }
}
