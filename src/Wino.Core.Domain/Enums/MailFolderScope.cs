namespace Wino.Core.Domain.Enums;

/// <summary>
/// Where a folder lives relative to the signed-in user's own mailbox: the IMAP namespace (RFC 2342) of the folder,
/// or <see cref="Shared"/> for the folders of a shared mailbox added to an account. Other folders are personal.
/// </summary>
public enum MailFolderScope
{
    Personal = 0,
    OtherUser = 1,
    Shared = 2
}
