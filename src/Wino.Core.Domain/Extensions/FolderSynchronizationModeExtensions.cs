using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Extensions;

public static class FolderSynchronizationModeExtensions
{
    /// <summary>
    /// What each provider did before the setting existed: IMAP and POP3 synchronize only system folders,
    /// Outlook, Gmail and Exchange every mail folder. An account that never chose a mode keeps this.
    /// </summary>
    public static FolderSynchronizationMode GetDefaultFolderSynchronizationMode(this MailProviderType providerType)
        => providerType is MailProviderType.IMAP4 or MailProviderType.POP3
            ? FolderSynchronizationMode.SystemFolders
            : FolderSynchronizationMode.AllFolders;

    public static FolderSynchronizationMode GetFolderSynchronizationMode(this MailAccount account)
        => account.Preferences?.FolderSynchronizationMode ?? account.ProviderType.GetDefaultFolderSynchronizationMode();

    /// <summary>
    /// The synchronization state the mode gives a folder, or null when the mode does not decide it: containers,
    /// virtual groups, shared mailboxes and folders outside the personal namespace keep their own rules.
    /// </summary>
    public static bool? GetSynchronizationStateForMode(this MailItemFolder folder, FolderSynchronizationMode mode)
    {
        if (folder == null ||
            !folder.IsSelectable ||
            folder.Scope != MailFolderScope.Personal ||
            folder.IsInSharedMailbox)
        {
            return null;
        }

        var isSystemFolder = folder.IsSystemFolder || folder.SpecialFolderType != SpecialFolderType.Other;
        return isSystemFolder || mode == FolderSynchronizationMode.AllFolders;
    }
}
