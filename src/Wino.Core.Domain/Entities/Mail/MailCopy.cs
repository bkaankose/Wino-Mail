using System;
using System.Collections.Generic;
using SQLite;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// Summary of the parsed MIME messages.
/// Wino will do non-network operations on this table and others from the original MIME.
/// </summary>
public class MailCopy
{
    /// <summary>
    /// Unique Id of the mail.
    /// </summary>
    [PrimaryKey]
    public Guid UniqueId { get; set; }

    /// <summary>
    /// Not unique id of the item. Some operations held on this Id, some on the UniqueId.
    /// Same message can be in different folder. In that case UniqueId is used.
    /// </summary>
    public string Id { get; set; }

    /// <summary>
    /// Folder that this mail belongs to.
    /// </summary>
    public Guid FolderId { get; set; }

    /// <summary>
    /// IMAP UID for this mail inside <see cref="FolderId"/>.
    /// UIDs are folder-local and must not be used as message identity.
    /// </summary>
    public uint ImapUid { get; set; }

    /// <summary>
    /// IMAP UIDVALIDITY captured with <see cref="ImapUid"/>.
    /// </summary>
    public uint ImapUidValidity { get; set; }

    /// <summary>
    /// Opaque POP3 UIDL. Sequence numbers are deliberately never persisted because they can
    /// change whenever the mailbox is compacted or messages are removed.
    /// </summary>
    public string Pop3Uidl { get; set; }

    /// <summary>
    /// Conversation id for the mail.
    /// </summary>
    public string ThreadId { get; set; }

    /// <summary>
    /// MIME MessageId if exists.
    /// </summary>
    public string MessageId { get; set; }

    /// <summary>
    /// References header from MIME
    /// </summary>
    public string References { get; set; }

    /// <summary>
    /// In-Reply-To header from MIME
    /// </summary>
    public string InReplyTo { get; set; }

    /// <summary>
    /// Name for the sender.
    /// </summary>
    public string FromName { get; set; }

    /// <summary>
    /// Address of the sender.
    /// </summary>
    public string FromAddress { get; set; }

    /// <summary>
    /// The To recipients as the list shows them for mail the user wrote ("Anna, ben@example.com").
    /// Null when it is not known yet; older rows are filled when they are listed.
    /// </summary>
    public string ToDisplay { get; set; }

    /// <summary>
    /// Subject of the mail.
    /// </summary>
    public string Subject { get; set; }

    /// <summary>
    /// Short preview of the content.
    /// </summary>
    public string PreviewText { get; set; }

    /// <summary>
    /// Date that represents this mail has been created in provider servers.
    /// Stored always in UTC, and always read back with a UTC kind.
    /// </summary>
    public DateTime CreationDate
    {
        get => _creationDate;
        set => _creationDate = value.AsStoredUtc();
    }

    private DateTime _creationDate;

    /// <summary>
    /// Importance of the mail.
    /// </summary>
    public MailImportance Importance { get; set; }

    /// <summary>
    /// Read status for the mail.
    /// </summary>
    public bool IsRead { get; set; }

    /// <summary>
    /// Flag status.
    /// Flagged for Outlook.
    /// Important for Gmail.
    /// </summary>
    public bool IsFlagged { get; set; }

    /// <summary>
    /// Whether this mail should stay pinned to the top locally.
    /// </summary>
    public bool IsPinned { get; set; }

    /// <summary>
    /// To support Outlook.
    /// Gmail doesn't use it.
    /// </summary>
    public bool IsFocused { get; set; }

    /// <summary>
    /// Whether mail has attachments included or not.
    /// </summary>
    public bool HasAttachments { get; set; }

    /// <summary>
    /// Type of mail item (regular mail, calendar invitation, calendar response, etc.).
    /// </summary>
    public MailItemType ItemType { get; set; } = MailItemType.Mail;

    /// <summary>
    /// Assigned draft id.
    /// </summary>
    public string DraftId { get; set; }

    public DraftSyncState DraftSyncState { get; set; }

    public int DraftSyncAttemptCount { get; set; }

    public DateTime? LastDraftSyncAttemptUtc { get; set; }

    public string LastDraftSyncError { get; set; }

    /// <summary>
    /// Whether this mail is only created locally.
    /// </summary>
    [Ignore]
    public bool IsLocalDraft => !string.IsNullOrEmpty(DraftId) && DraftId.StartsWith(Constants.LocalDraftStartPrefix);

    [Ignore]
    public bool IsDraftSyncFailed => IsLocalDraft && DraftSyncState == DraftSyncState.SyncFailed;

    /// <summary>
    /// Whether this copy is draft or not.
    /// </summary>
    public bool IsDraft { get; set; }

    /// <summary>
    /// When the server sends this message, which it holds until then; null when the server holds nothing. Such a
    /// message is no longer a draft: it can only be read, or have its sending cancelled.
    /// </summary>
    public DateTime? ServerScheduledSendUtc { get; set; }

    /// <summary>
    /// The message size in bytes as the server reported it in the synchronization it already does (Gmail sizeEstimate,
    /// IMAP RFC822.SIZE, EWS Size, MAPI PidTagMessageSize, Graph PidTagMessageSize on a message fetched by id); null
    /// when the server did not say, and for mail stored before the column existed.
    /// </summary>
    public long? MessageSize { get; set; }

    /// <summary>
    /// File id that this mail is assigned to.
    /// This Id is immutable. It's used to find the file in the file system.
    /// Even after mapping local draft to remote draft, it will not change.
    /// </summary>
    public Guid FileId { get; set; }

    /// <summary>
    /// Folder that this mail is assigned to.
    /// Warning: This field is not populated by queries.
    /// Services or View Models are responsible for populating this field.
    /// </summary>
    [Ignore]
    public MailItemFolder AssignedFolder { get; set; }

    /// <summary>
    /// Account that this mail is assigned to.
    /// Warning: This field is not populated by queries.
    /// Services or View Models are responsible for populating this field.
    /// </summary>
    [Ignore]
    public MailAccount AssignedAccount { get; set; }

    /// <summary>
    /// Contact information of the sender if exists.
    /// Warning: This field is not populated by queries.
    /// Services or View Models are responsible for populating this field.
    /// </summary>
    [Ignore]
    public AccountContact SenderContact { get; set; }

    [Ignore]
    public bool IsReadReceiptRequested { get; set; }

    [Ignore]
    public SentMailReceiptStatus ReadReceiptStatus { get; set; }

    [Ignore]
    public DateTime? ReadReceiptAcknowledgedAtUtc { get; set; }

    [Ignore]
    public Guid? ReadReceiptMessageUniqueId { get; set; }

    [Ignore]
    public List<MailCategory> Categories { get; set; } = [];

    /// <summary>
    /// Non-inline attachments found when the stored MIME was indexed; null when it was not. It wins over
    /// <see cref="HasAttachments"/>, which is the server's guess and is not rewritten.
    /// </summary>
    [Ignore]
    public int? IndexedAttachmentCount { get; set; }

    /// <summary>
    /// Whether the message has attachments as the mail list shows it: the attachment index once the message was parsed,
    /// else the server's flag. Filters use the same rule (MailService.ShowsAttachmentsClause in SQL).
    /// </summary>
    [Ignore]
    public bool ShowsAttachments => IndexedAttachmentCount is int count ? count > 0 : HasAttachments;

    /// <summary>
    /// Passive intelligence artifacts loaded from the separate local intelligence store.
    /// </summary>
    [Ignore]
    public MailIntelligenceMetadata? IntelligenceMetadata { get; set; }

    public IEnumerable<Guid> GetContainingIds() => [UniqueId];
    public override string ToString() => $"{Subject} <-> {Id}";
}
