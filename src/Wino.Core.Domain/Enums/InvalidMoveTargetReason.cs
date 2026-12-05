namespace Wino.Core.Domain.Enums;

public enum InvalidMoveTargetReason
{
    NonMoveTarget, // This folder does not allow moving mails.
    MultipleAccounts, // Multiple mails from different accounts cannot be moved.
    CrossAccountNotSupported, // The mail cannot be moved into another account's folder.
    CrossMailbox // The mail cannot be moved between the account's own mailbox and a shared mailbox, or between two shared mailboxes.
}
