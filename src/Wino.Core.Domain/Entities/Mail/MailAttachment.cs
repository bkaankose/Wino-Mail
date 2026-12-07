using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>One attachment part of a stored message, indexed so the person hub can list files without opening MIME.</summary>
public class MailAttachment
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed(Name = "IX_MailAttachment_Account_File", Order = 1)]
    public Guid AccountId { get; set; }

    [Indexed(Name = "IX_MailAttachment_Account_File", Order = 2)]
    public Guid FileId { get; set; }

    /// <summary>Zero-based ordinal of the part among all enumerated parts of the message, inline parts included.</summary>
    public int PartIndex { get; set; }

    public string FileName { get; set; }

    [Indexed(Name = "IX_MailAttachment_NormalizedFileName")]
    public string NormalizedFileName { get; set; }

    public string ContentType { get; set; }

    public long Size { get; set; }

    public string ContentId { get; set; }

    public bool IsInline { get; set; }

    public static string NormalizeFileName(string fileName) => fileName?.Trim().ToLowerInvariant();
}
