using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Models.SharedMailboxes;

public enum SharedMailboxAddStatus
{
    Added,
    InvalidAddress,

    /// <summary>The address is the account's own address or one of its aliases.</summary>
    OwnAddress,
    AlreadyAdded,
    NoAccess,
    NotSupported,
    Failed
}

/// <summary>The outcome of adding a shared mailbox; <see cref="Mailbox"/> is set when it was added.</summary>
public sealed record SharedMailboxAddResult(
    SharedMailboxAddStatus Status,
    SharedMailbox Mailbox = null,
    string ErrorMessage = null);
