#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Mail.ViewModels.Requests;

/// <summary>
/// A server moves mail only inside one mailbox, so the folders offered for moving mail of an account are those of
/// the mailbox that holds the mail: the account's own mailbox or one of its shared mailboxes. Other accounts' folders
/// stay, because moving across accounts copies the mail. Accounts without shared mailboxes keep every folder.
/// </summary>
public static class MailboxMoveTargets
{
    public static List<IMailItemFolder> ForMails(List<IMailItemFolder> targets, IEnumerable<MailCopy> mails)
    {
        if (targets == null || mails == null)
            return targets ?? [];

        var mailList = mails.Where(mail => mail?.AssignedAccount != null).ToList();
        var accountIds = mailList.Select(mail => mail.AssignedAccount.Id).Distinct().ToList();

        if (accountIds.Count != 1)
            return targets;

        var sourceAccountId = accountIds[0];
        var mailboxes = mailList.Select(mail => MailboxKey(mail.AssignedFolder)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (mailboxes.Count == 1 && mailboxes[0].Length == 0 && !ContainsSharedMailboxFolder(targets, sourceAccountId))
            return targets;

        // Mail from several mailboxes has no common folder to go to inside the account.
        var mailbox = mailboxes.Count == 1 ? mailboxes[0] : null;

        return Prune(targets, sourceAccountId, mailbox);
    }

    private static List<IMailItemFolder> Prune(IEnumerable<IMailItemFolder> folders, Guid sourceAccountId, string? mailbox)
    {
        var kept = new List<IMailItemFolder>();

        foreach (var folder in folders)
        {
            if (folder == null)
                continue;

            if (!IsOfAccount(folder, sourceAccountId))
            {
                kept.Add(folder);
                continue;
            }

            var children = folder.ChildFolders?.Count > 0 ? Prune(folder.ChildFolders, sourceAccountId, mailbox) : [];
            var isInMailbox = mailbox != null && string.Equals(MailboxKey(folder), mailbox, StringComparison.OrdinalIgnoreCase);

            if (isInMailbox)
            {
                if (folder.ChildFolders != null && !children.SequenceEqual(folder.ChildFolders))
                    folder.ChildFolders = children;

                kept.Add(folder);
            }
            else if (children.Count > 0)
            {
                kept.Add(new MailItemFolder
                {
                    Id = folder.Id,
                    MailAccountId = folder.MailAccountId,
                    FolderName = folder.FolderName,
                    DisplayName = folder.DisplayName,
                    OwnerName = folder.OwnerName,
                    Scope = folder.Scope,
                    IsContainer = true,
                    ChildFolders = children
                });
            }
        }

        return kept;
    }

    private static bool ContainsSharedMailboxFolder(IEnumerable<IMailItemFolder> folders, Guid accountId)
        => folders.Any(folder => folder != null
                                 && IsOfAccount(folder, accountId)
                                 && (folder.IsInSharedMailbox || (folder.ChildFolders?.Count > 0 && ContainsSharedMailboxFolder(folder.ChildFolders, accountId))));

    // The virtual More and Categories groups of the account's own tree carry no account id.
    private static bool IsOfAccount(IMailItemFolder folder, Guid accountId)
        => folder.MailAccountId == accountId || folder.MailAccountId == Guid.Empty;

    private static string MailboxKey(IMailItemFolder? folder) => folder?.MailboxAddress?.Trim() ?? string.Empty;
}
