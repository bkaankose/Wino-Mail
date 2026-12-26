#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MimeBackfill;

namespace Wino.Services;

public sealed class MimeBackfillStore : BaseDatabaseService, IMimeBackfillStore
{
    // Shared mailbox folders go last; each copy of a message (Gmail labels share the file id) competes by its folder.
    private static readonly string FolderPrioritySql =
        $"""
         CASE
           WHEN (f.MailboxAddress IS NOT NULL AND f.MailboxAddress <> '') OR f.Scope <> {(int)MailFolderScope.Personal} THEN 4
           WHEN f.SpecialFolderType = {(int)SpecialFolderType.Inbox} THEN 0
           WHEN f.SpecialFolderType = {(int)SpecialFolderType.Sent} THEN 1
           WHEN f.SpecialFolderType = {(int)SpecialFolderType.Archive} THEN 2
           ELSE 3
         END
         """;

    private static readonly string CandidateFilterSql =
        $"""
         FROM MailCopy m
         JOIN MailItemFolder f ON f.Id = m.FolderId
         WHERE f.MailAccountId = ?
           AND f.IsSynchronizationEnabled = 1
           AND f.SpecialFolderType NOT IN ({(int)SpecialFolderType.Junk}, {(int)SpecialFolderType.Deleted}, {(int)SpecialFolderType.Draft})
           AND m.IsDraft = 0
           AND m.Id IS NOT NULL AND m.Id <> ''
           AND (m.DraftId IS NULL OR substr(m.DraftId, 1, {Constants.LocalDraftStartPrefix.Length}) <> '{Constants.LocalDraftStartPrefix}')
           AND NOT EXISTS (SELECT 1 FROM MailAttachmentIndexState s WHERE s.FileId = m.FileId)
         """;

    public MimeBackfillStore(IDatabaseService databaseService, IMessenger messenger) : base(databaseService, messenger)
    {
    }

    public async Task<List<MimeBackfillCandidate>> GetCandidatesAsync(Guid accountId, DateTime? notBeforeUtc, MimeBackfillCandidate? after, int limit,
        CancellationToken cancellationToken = default)
    {
        if (limit <= 0)
            return [];

        cancellationToken.ThrowIfCancellationRequested();

        var parameters = new List<object> { accountId };
        var dateFilter = string.Empty;

        if (notBeforeUtc is DateTime notBefore)
        {
            dateFilter = " AND m.CreationDate >= ?";
            parameters.Add(notBefore);
        }

        var cursorFilter = string.Empty;

        if (after != null)
        {
            cursorFilter = " AND (SizeTier > ? OR (SizeTier = ? AND (FolderPriority > ? OR (FolderPriority = ? AND (CreationDate < ? OR (CreationDate = ? AND FileId > ?))))))";
            parameters.Add(after.SizeTier);
            parameters.Add(after.SizeTier);
            parameters.Add(after.FolderPriority);
            parameters.Add(after.FolderPriority);
            parameters.Add(after.CreationDate);
            parameters.Add(after.CreationDate);
            parameters.Add(after.FileId);
        }

        parameters.Add(limit);

        var rows = await Connection.QueryAsync<CandidateRow>(
            $"""
             WITH ranked AS (
               SELECT m.UniqueId AS MailUniqueId, m.FileId AS FileId, m.CreationDate AS CreationDate, {FolderPrioritySql} AS FolderPriority,
                      CASE WHEN m.MessageSize > {MimeBackfillCandidate.LargeMessageBytes} THEN 1 ELSE 0 END AS SizeTier
               {CandidateFilterSql}{dateFilter}
             ),
             best AS (
               SELECT MailUniqueId, FileId, CreationDate, FolderPriority, SizeTier,
                      ROW_NUMBER() OVER (PARTITION BY FileId ORDER BY FolderPriority, CreationDate DESC, MailUniqueId) AS RowNumber
               FROM ranked
             )
             SELECT MailUniqueId, FileId, CreationDate, FolderPriority, SizeTier FROM best
             WHERE RowNumber = 1{cursorFilter}
             ORDER BY SizeTier, FolderPriority, CreationDate DESC, FileId
             LIMIT ?
             """,
            parameters.ToArray()).ConfigureAwait(false);

        return rows.Select(row => new MimeBackfillCandidate(row.MailUniqueId, row.FileId, row.CreationDate, row.FolderPriority, row.SizeTier)).ToList();
    }

    public Task<int> CountCandidatesAsync(Guid accountId, DateTime? notBeforeUtc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return notBeforeUtc is DateTime notBefore
            ? Connection.ExecuteScalarAsync<int>($"SELECT COUNT(DISTINCT m.FileId) {CandidateFilterSql} AND m.CreationDate >= ?", accountId, notBefore)
            : Connection.ExecuteScalarAsync<int>($"SELECT COUNT(DISTINCT m.FileId) {CandidateFilterSql}", accountId);
    }

    private sealed class CandidateRow
    {
        public Guid MailUniqueId { get; set; }
        public Guid FileId { get; set; }
        public DateTime CreationDate { get; set; }
        public int FolderPriority { get; set; }
        public int SizeTier { get; set; }
    }
}
