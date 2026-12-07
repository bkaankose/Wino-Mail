using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>Marks a stored message whose attachment parts are in <see cref="MailAttachment"/>.</summary>
public class MailAttachmentIndexState
{
    [PrimaryKey]
    public Guid FileId { get; set; }

    [Indexed]
    public Guid AccountId { get; set; }

    public DateTime IndexedUtc { get; set; }

    /// <summary>Non-inline attachments only.</summary>
    public int AttachmentCount { get; set; }

    /// <summary>0 when S/MIME content was not opened, so the list may be incomplete.</summary>
    public int ParserVersion { get; set; }
}
