using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Mail;

/// <summary>
/// Another mailbox the account's user can open, added by its address because the provider cannot list them. Its
/// folders are stored as <see cref="MailItemFolder"/> rows of the account with <see cref="MailItemFolder.MailboxAddress"/>
/// set to <see cref="Address"/>, under one container row whose remote id is <see cref="RootFolderId"/>.
/// </summary>
public class SharedMailbox
{
    [PrimaryKey]
    public Guid Id { get; set; }

    [Indexed]
    public Guid AccountId { get; set; }

    /// <summary>The mailbox's SMTP address, trimmed. Compared ignoring case.</summary>
    public string Address { get; set; }

    public string DisplayName { get; set; }

    /// <summary>The remote id of the mailbox's folder root, which is also the remote id of its container folder row.</summary>
    public string RootFolderId { get; set; }

    /// <summary>The provider's folder-list delta state for this mailbox.</summary>
    public string FolderDeltaLink { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
