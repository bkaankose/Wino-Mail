using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Folders;

public interface IMailItemFolder
{
    string BackgroundColorHex { get; set; }
    string DeltaToken { get; set; }
    string FolderName { get; set; }
    string DisplayName { get; set; }
    string ResolvedDisplayName { get; }
    string QualifiedDisplayName { get; }
    string OwnerName { get; set; }
    MailFolderScope Scope { get; set; }
    bool IsContainer { get; set; }
    bool IsSharedOwnerNode { get; set; }
    string MyRights { get; set; }
    string MailboxAddress { get; set; }
    SpecialFolderType MailboxRole { get; set; }
    bool IsInSharedMailbox { get; }
    bool IsSharedMailboxContainer { get; }
    SpecialFolderType RoleInMailbox { get; }
    bool HasKnownRight(char right);
    long HighestModeSeq { get; set; }
    uint HighestKnownUid { get; set; }
    Guid Id { get; set; }
    bool IsHidden { get; set; }
    bool IsJumpListEnabled { get; set; }
    bool IsSticky { get; set; }
    bool IsSynchronizationEnabled { get; set; }
    bool IsSystemFolder { get; set; }
    DateTime? LastSynchronizedDate { get; set; }
    DateTime? LastUidReconcileUtc { get; set; }
    Guid MailAccountId { get; set; }
    string ParentRemoteFolderId { get; set; }
    string RemoteFolderId { get; set; }
    SpecialFolderType SpecialFolderType { get; set; }
    string TextColorHex { get; set; }
    uint UidValidity { get; set; }
    List<IMailItemFolder> ChildFolders { get; set; }
    bool IsMoveTarget { get; }
    bool IsSelectable { get; }
    bool ShowUnreadCount { get; set; }
    bool IsCountedInAccountTotal { get; set; }

    bool ContainsSpecialFolderType(SpecialFolderType type);
}
