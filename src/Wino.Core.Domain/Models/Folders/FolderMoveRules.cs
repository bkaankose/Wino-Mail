#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Folders;

/// <summary>
/// Which folder may be moved where, shared by every head and by the request pipeline. System folders (Inbox, Sent and
/// the others) stay where they are and take no folders, the same rule as creating a subfolder.
/// </summary>
public static class FolderMoveRules
{
    public static bool CanBeMoved(IMailItemFolder? folder)
        => folder is MailItemFolder { IsContainer: false, IsSelectable: true, IsSystemFolder: false } mailFolder
           && mailFolder.SpecialFolderType == SpecialFolderType.Other
           && mailFolder.RoleInMailbox == SpecialFolderType.Other
           && !string.IsNullOrEmpty(mailFolder.RemoteFolderId)
           && (mailFolder.Scope == MailFolderScope.Personal || mailFolder.HasKnownRight('x'));

    /// <param name="accountFolders">The folders of the account, to refuse a move into the folder's own subfolders.</param>
    public static bool CanMoveInto(IMailItemFolder? folder, IMailItemFolder? newParent, IEnumerable<IMailItemFolder>? accountFolders)
    {
        if (!CanBeMoved(folder) || folder is not MailItemFolder source || newParent is not MailItemFolder target)
            return false;

        if (target.Id == source.Id
            || target.MailAccountId != source.MailAccountId
            || target.Scope != source.Scope
            || !MailItemFolder.AreInSameMailbox(source, target))
        {
            return false;
        }

        if (target.IsContainer
            || !target.IsSelectable
            || target.IsSystemFolder
            || target.SpecialFolderType != SpecialFolderType.Other
            || target.RoleInMailbox != SpecialFolderType.Other
            || string.IsNullOrEmpty(target.RemoteFolderId)
            || (target.Scope != MailFolderScope.Personal && !target.HasKnownRight('k')))
        {
            return false;
        }

        if (string.Equals(source.ParentRemoteFolderId, target.RemoteFolderId, StringComparison.Ordinal))
            return false;

        return !IsInside(target, source, accountFolders);
    }

    /// <summary>Whether the folder sits under another folder and may leave it for the top level of the account's own mailbox.</summary>
    public static bool CanMoveToTopLevel(IMailItemFolder? folder, IEnumerable<IMailItemFolder>? accountFolders)
    {
        if (!CanBeMoved(folder) || folder is not MailItemFolder { Scope: MailFolderScope.Personal, IsInSharedMailbox: false } source)
            return false;

        return FindParent(source, accountFolders) is { IsContainer: false };
    }

    private static bool IsInside(MailItemFolder folder, MailItemFolder ancestor, IEnumerable<IMailItemFolder>? accountFolders)
    {
        var folders = accountFolders?.OfType<MailItemFolder>().ToList();
        var current = folder;

        for (var depth = 0; depth < 64; depth++)
        {
            if (string.Equals(current.ParentRemoteFolderId, ancestor.RemoteFolderId, StringComparison.Ordinal))
                return true;

            if (FindParent(current, folders) is not { } parent)
                return false;

            current = parent;
        }

        return true;
    }

    private static MailItemFolder? FindParent(MailItemFolder folder, IEnumerable<IMailItemFolder>? accountFolders)
    {
        if (string.IsNullOrEmpty(folder.ParentRemoteFolderId) || accountFolders == null)
            return null;

        return accountFolders
            .OfType<MailItemFolder>()
            .FirstOrDefault(candidate => candidate.MailAccountId == folder.MailAccountId
                                         && candidate.Id != folder.Id
                                         && string.Equals(candidate.RemoteFolderId, folder.ParentRemoteFolderId, StringComparison.Ordinal));
    }
}
