#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using MimeKit;
using MimeKit.Cryptography;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Interfaces;
using Wino.Services.Interfaces;
using Wino.Services.Models.MailItem;

namespace Wino.Services;

/// <remarks>
/// Depends on nothing but the database and the certificate service: the MIME store and the mail service call it,
/// so taking either of them would make a cycle.
/// </remarks>
public sealed class MailAttachmentIndexService : BaseDatabaseService, IMailAttachmentIndexService
{
    internal const string DeleteAccountAttachmentsSql = "DELETE FROM MailAttachment WHERE AccountId = ?";
    internal const string DeleteAccountStatesSql = "DELETE FROM MailAttachmentIndexState WHERE AccountId = ?";
    internal const string DeleteOrphanAttachmentsSql = "DELETE FROM MailAttachment WHERE AccountId = ? AND FileId NOT IN (SELECT FileId FROM MailCopy)";
    internal const string DeleteOrphanStatesSql = "DELETE FROM MailAttachmentIndexState WHERE AccountId = ? AND FileId NOT IN (SELECT FileId FROM MailCopy)";

    private readonly Func<SecureMimeContext> _secureMimeContextFactory;

    public MailAttachmentIndexService(IDatabaseService databaseService, IMessenger messenger, ISmimeCertificateService smimeCertificateService)
        : base(databaseService, messenger)
    {
        ArgumentNullException.ThrowIfNull(smimeCertificateService);
        _secureMimeContextFactory = () => smimeCertificateService.CreateContext();
    }

    public async Task<MailAttachmentPartList> EnsureIndexedAsync(Guid accountId, Guid fileId, MimeMessage message, CancellationToken cancellationToken = default)
    {
        var parts = MailAttachmentParts.Enumerate(message, _secureMimeContextFactory);
        var parserVersion = GetParserVersion(parts);
        var attachmentCount = parts.Parts.Count(part => !part.IsInline);

        cancellationToken.ThrowIfCancellationRequested();

        var state = await GetStateAsync(fileId).ConfigureAwait(false);

        if (state == null || state.AccountId != accountId || state.ParserVersion != parserVersion || state.AttachmentCount != attachmentCount)
            await WriteAsync(accountId, fileId, parts, cancellationToken).ConfigureAwait(false);

        return parts;
    }

    public Task IndexAsync(Guid accountId, Guid fileId, MimeMessage message, bool allowDecryption, CancellationToken cancellationToken = default)
    {
        var parts = MailAttachmentParts.Enumerate(message, allowDecryption ? _secureMimeContextFactory : null);
        return WriteAsync(accountId, fileId, parts, cancellationToken);
    }

    public Task<MailAttachmentIndexState> GetStateAsync(Guid fileId)
        => Connection.FindAsync<MailAttachmentIndexState>(fileId);

    public async Task<Dictionary<Guid, int>> GetAttachmentCountsAsync(IReadOnlyCollection<Guid> fileIds)
    {
        var counts = new Dictionary<Guid, int>();

        if (fileIds == null || fileIds.Count == 0)
            return counts;

        foreach (var chunk in SqliteVariableLimit.Batch(fileIds.Distinct()))
        {
            var placeholders = string.Join(",", chunk.Select(static _ => "?"));
            var rows = await Connection.QueryAsync<AttachmentCountRow>(
                $"SELECT FileId, AttachmentCount FROM MailAttachmentIndexState WHERE FileId IN ({placeholders})",
                chunk.Cast<object>().ToArray()).ConfigureAwait(false);

            foreach (var row in rows)
                counts[row.FileId] = row.AttachmentCount;
        }

        return counts;
    }

    public async Task DeleteIfUnreferencedAsync(Guid fileId)
    {
        var references = await Connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM MailCopy WHERE FileId = ?", fileId).ConfigureAwait(false);

        if (references > 0)
            return;

        await Connection.RunInTransactionAsync(transaction =>
        {
            transaction.Execute("DELETE FROM MailAttachment WHERE FileId = ?", fileId);
            transaction.Execute("DELETE FROM MailAttachmentIndexState WHERE FileId = ?", fileId);
        }).ConfigureAwait(false);
    }

    public Task DeleteOrphansAsync(Guid accountId)
        => Connection.RunInTransactionAsync(transaction =>
        {
            transaction.Execute(DeleteOrphanAttachmentsSql, accountId);
            transaction.Execute(DeleteOrphanStatesSql, accountId);
        });

    public Task DeleteAccountAsync(Guid accountId)
        => Connection.RunInTransactionAsync(transaction =>
        {
            transaction.Execute(DeleteAccountAttachmentsSql, accountId);
            transaction.Execute(DeleteAccountStatesSql, accountId);
        });

    private static int GetParserVersion(MailAttachmentPartList parts)
        => parts.IsComplete ? MailAttachmentParts.ParserVersion : MailAttachmentParts.IncompleteParserVersion;

    private Task WriteAsync(Guid accountId, Guid fileId, MailAttachmentPartList parts, CancellationToken cancellationToken)
    {
        var rows = parts.Parts.Select(part => CreateRow(accountId, fileId, part)).ToList();
        var state = new MailAttachmentIndexState
        {
            FileId = fileId,
            AccountId = accountId,
            IndexedUtc = DateTime.UtcNow,
            AttachmentCount = parts.Parts.Count(part => !part.IsInline),
            ParserVersion = GetParserVersion(parts)
        };

        cancellationToken.ThrowIfCancellationRequested();

        return Connection.RunInTransactionAsync(transaction =>
        {
            transaction.Execute("DELETE FROM MailAttachment WHERE AccountId = ? AND FileId = ?", accountId, fileId);

            if (rows.Count > 0)
                transaction.InsertAll(rows, typeof(MailAttachment), runInTransaction: false);

            transaction.InsertOrReplace(state, typeof(MailAttachmentIndexState));

            // The stored flag follows the index once a message is parsed, so filters can read the column alone.
            var hasFiles = state.AttachmentCount > 0;
            transaction.Execute("UPDATE MailCopy SET HasAttachments = ? WHERE FileId = ? AND HasAttachments <> ?", hasFiles, fileId, hasFiles);
        });
    }

    private static MailAttachment CreateRow(Guid accountId, Guid fileId, MailAttachmentPart part)
    {
        var fileName = MailAttachmentParts.DisplayFileName(part.Part);

        return new MailAttachment
        {
            Id = CreateRowId(fileId, part.PartIndex),
            AccountId = accountId,
            FileId = fileId,
            PartIndex = part.PartIndex,
            FileName = fileName,
            NormalizedFileName = MailAttachment.NormalizeFileName(fileName),
            ContentType = part.Part.ContentType?.MimeType ?? string.Empty,
            Size = MailAttachmentParts.MeasureDecodedSize(part.Part),
            ContentId = part.Part.ContentId ?? string.Empty,
            IsInline = part.IsInline
        };
    }

    // A re-index writes the same id for the same part, so lists that reconcile by id keep their rows.
    private static Guid CreateRowId(Guid fileId, int partIndex)
    {
        Span<byte> bytes = stackalloc byte[16];
        fileId.TryWriteBytes(bytes);

        var index = partIndex + 1;
        bytes[12] ^= (byte)(index >> 24);
        bytes[13] ^= (byte)(index >> 16);
        bytes[14] ^= (byte)(index >> 8);
        bytes[15] ^= (byte)index;

        return new Guid(bytes);
    }

    private sealed class AttachmentCountRow
    {
        public Guid FileId { get; set; }
        public int AttachmentCount { get; set; }
    }
}
