using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;
using Wino.Core.Domain.Entities.Mail;
using Wino.Services.Models.MailItem;

namespace Wino.Services.Interfaces;

/// <summary>
/// Keeps <see cref="MailAttachment"/> rows for stored messages. Rows outlive the MIME cache and go when the last
/// mail copy with the file id goes.
/// </summary>
public interface IMailAttachmentIndexService
{
    /// <summary>
    /// The reader's path: enumerates with S/MIME opened and rewrites the rows when the state is missing, came from
    /// another parser version, or counts a different number of attachments.
    /// </summary>
    Task<MailAttachmentPartList> EnsureIndexedAsync(Guid accountId, Guid fileId, MimeMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the rows and state of <paramref name="fileId"/>. Without decryption a message with S/MIME content
    /// is stored with <see cref="MailAttachmentParts.IncompleteParserVersion"/>.
    /// </summary>
    Task IndexAsync(Guid accountId, Guid fileId, MimeMessage message, bool allowDecryption, CancellationToken cancellationToken = default);

    Task<MailAttachmentIndexState> GetStateAsync(Guid fileId);

    /// <summary>Non-inline attachment counts of the file ids that have been indexed; others are absent.</summary>
    Task<Dictionary<Guid, int>> GetAttachmentCountsAsync(IReadOnlyCollection<Guid> fileIds);

    Task DeleteIfUnreferencedAsync(Guid fileId);

    Task DeleteOrphansAsync(Guid accountId);

    Task DeleteAccountAsync(Guid accountId);
}
