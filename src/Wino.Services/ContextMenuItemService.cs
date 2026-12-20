using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Menus;
using Wino.Services.Interfaces;

namespace Wino.Services;

public class ContextMenuItemService(
    IMailProviderRegistry providers,
    IMailSnoozeService snoozeService = null,
    IPlatformCapabilities capabilities = null,
    IIgnoredThreadService ignoredThreads = null,
    ISenderBlockService senderBlocks = null,
    IMailFollowUpService followUps = null) : IContextMenuItemService
{
    public virtual IEnumerable<FolderOperationMenuItem> GetFolderContextMenuActions(bool isSticky, bool isSystemFolder, bool canRenameAndDelete = true, bool canCreateSubFolder = true, bool canEmpty = true)
    {
        var pinGroup = new List<FolderOperationMenuItem>
        {
            FolderOperationMenuItem.Create(isSticky ? FolderOperation.Unpin : FolderOperation.Pin)
        };

        // Disabled for system folders, and left out of a shared folder whose rights do not allow them.
        var editGroup = new List<FolderOperationMenuItem>();

        if (canRenameAndDelete)
            editGroup.Add(FolderOperationMenuItem.Create(FolderOperation.Rename, !isSystemFolder));

        if (canCreateSubFolder)
            editGroup.Add(FolderOperationMenuItem.Create(FolderOperation.CreateSubFolder, !isSystemFolder));

        editGroup.Add(FolderOperationMenuItem.Create(FolderOperation.MarkAllAsRead));

        var removeGroup = new List<FolderOperationMenuItem>();

        if (canRenameAndDelete)
            removeGroup.Add(FolderOperationMenuItem.Create(FolderOperation.Delete, !isSystemFolder));

        if (canEmpty)
            removeGroup.Add(FolderOperationMenuItem.Create(FolderOperation.Empty));

        return JoinGroups(pinGroup, editGroup, removeGroup);
    }

    public virtual IEnumerable<FolderOperationMenuItem> GetSharedMailboxContextMenuActions(bool isSticky, bool canOpenSettings)
    {
        var pinGroup = new List<FolderOperationMenuItem>
        {
            FolderOperationMenuItem.Create(isSticky ? FolderOperation.Unpin : FolderOperation.Pin)
        };

        var editGroup = new List<FolderOperationMenuItem>
        {
            FolderOperationMenuItem.Create(FolderOperation.Rename),
            FolderOperationMenuItem.Create(FolderOperation.CreateSubFolder),
            FolderOperationMenuItem.Create(FolderOperation.MarkAllAsRead)
        };

        var settingsGroup = new List<FolderOperationMenuItem>();

        if (canOpenSettings)
            settingsGroup.Add(FolderOperationMenuItem.Create(FolderOperation.ManageSharedMailbox));

        return JoinGroups(pinGroup, editGroup, settingsGroup);
    }

    public virtual IEnumerable<FolderOperationMenuItem> GetVirtualFolderContextMenuActions(bool hasAccount, bool isInAccountList, bool canMoveUp, bool canMoveDown)
    {
        var editGroup = new List<FolderOperationMenuItem>
        {
            FolderOperationMenuItem.Create(FolderOperation.EditVirtualFolder)
        };

        var mailGroup = new List<FolderOperationMenuItem>
        {
            FolderOperationMenuItem.Create(FolderOperation.MarkAllAsRead),
            FolderOperationMenuItem.Create(FolderOperation.ArchiveAllMail),
            FolderOperationMenuItem.Create(FolderOperation.DeleteAllMail)
        };

        var orderGroup = new List<FolderOperationMenuItem>
        {
            FolderOperationMenuItem.Create(FolderOperation.MoveVirtualFolderUp, canMoveUp && !isInAccountList),
            FolderOperationMenuItem.Create(FolderOperation.MoveVirtualFolderDown, canMoveDown && !isInAccountList)
        };

        var accountGroup = new List<FolderOperationMenuItem>();

        if (hasAccount)
        {
            accountGroup.Add(FolderOperationMenuItem.Create(isInAccountList ? FolderOperation.MoveVirtualFolderBack : FolderOperation.ShowVirtualFolderInAccountList));
            accountGroup.Add(FolderOperationMenuItem.Create(FolderOperation.HideVirtualFolderInAccount));
        }

        return JoinGroups(editGroup, mailGroup, orderGroup, accountGroup);
    }

    /// <summary>The groups in order with one separator between non-empty groups, never at either end.</summary>
    private static List<FolderOperationMenuItem> JoinGroups(params List<FolderOperationMenuItem>[] groups)
    {
        var list = new List<FolderOperationMenuItem>();

        foreach (var group in groups.Where(group => group.Count > 0))
        {
            if (list.Count > 0)
                list.Add(FolderOperationMenuItem.Create(FolderOperation.Seperator));

            list.AddRange(group);
        }

        return list;
    }
    public virtual IEnumerable<MailOperationMenuItem> GetMailItemContextMenuActions(IEnumerable<MailCopy> selectedMailItems)
    {
        var selectedItems = selectedMailItems?
            .Where(static item => item != null)
            .ToList() ?? [];

        // A message the server holds until its send time can only have its sending cancelled, from the reader.
        if (selectedItems.Count == 0 || selectedItems.Any(static item => item.ServerScheduledSendUtc.HasValue))
            return [];

        var operationList = new List<MailOperationMenuItem>();

        // Disable archive button for Archive folder itself.

        bool isArchiveFolder = selectedItems.All(a => a.AssignedFolder.RoleInMailbox == SpecialFolderType.Archive);
        bool isDraftOrSent = selectedItems.All(a => a.AssignedFolder.RoleInMailbox == SpecialFolderType.Draft || a.AssignedFolder.RoleInMailbox == SpecialFolderType.Sent);
        bool isJunkFolder = selectedItems.All(a => a.AssignedFolder.RoleInMailbox == SpecialFolderType.Junk);
        bool isPop3 = selectedItems.All(a => a.AssignedAccount?.ProviderType == MailProviderType.POP3);

        bool isSingleItem = selectedItems.Count == 1;

        MailCopy singleItem = selectedItems[0];

        if (isSingleItem && singleItem.IsLocalDraft)
        {
            operationList.Add(MailOperationMenuItem.Create(MailOperation.RetryDraftUpload));
            operationList.Add(MailOperationMenuItem.Create(MailOperation.Seperator));
        }

        operationList.Add(CreateQuickAction(MailOperation.Reply));
        operationList.Add(CreateQuickAction(MailOperation.ReplyAll));
        operationList.Add(CreateQuickAction(MailOperation.Forward));
        operationList.Add(CreateQuickAction(MailOperation.Seperator));
        operationList.Add(CreateQuickAction(isArchiveFolder ? MailOperation.UnArchive : MailOperation.Archive));
        operationList.Add(CreateQuickAction(MailOperation.SoftDelete));
        operationList.Add(MailOperationMenuItem.Create(MailOperation.Seperator));

        operationList.Add(MailOperationMenuItem.Create(MailOperation.Move, !isDraftOrSent));

        if (isSingleItem && !singleItem.IsDraft)
        {
            operationList.Add(MailOperationMenuItem.Create(MailOperation.CreateTask, placement: MailOperationMenuPlacement.CreateSubmenu));
            operationList.Add(MailOperationMenuItem.Create(MailOperation.CreateEvent, placement: MailOperationMenuPlacement.CreateSubmenu));
        }

        // Independent flag, read etc.
        if (isSingleItem)
        {
            if (singleItem.IsFlagged)
                operationList.Add(MailOperationMenuItem.Create(MailOperation.ClearFlag));
            else
                operationList.Add(MailOperationMenuItem.Create(MailOperation.SetFlag));

            if (singleItem.IsRead)
                operationList.Add(MailOperationMenuItem.Create(MailOperation.MarkAsUnread));
            else
                operationList.Add(MailOperationMenuItem.Create(MailOperation.MarkAsRead));
        }
        else
        {
            bool isAllRead = selectedItems.All(a => a.IsRead);
            bool isAllUnread = selectedItems.All(a => !a.IsRead);
            bool isAllFlagged = selectedItems.All(a => a.IsFlagged);
            bool isAllNotFlagged = selectedItems.All(a => !a.IsFlagged);

            List<MailOperationMenuItem> readOperations = (isAllRead, isAllUnread) switch
            {
                (true, false) => [MailOperationMenuItem.Create(MailOperation.MarkAsUnread)],
                (false, true) => [MailOperationMenuItem.Create(MailOperation.MarkAsRead)],
                _ => [MailOperationMenuItem.Create(MailOperation.MarkAsRead), MailOperationMenuItem.Create(MailOperation.MarkAsUnread)]
            };
            operationList.AddRange(readOperations);

            List<MailOperationMenuItem> flagsOperations = (isAllFlagged, isAllNotFlagged) switch
            {
                (true, false) => [MailOperationMenuItem.Create(MailOperation.ClearFlag)],
                (false, true) => [MailOperationMenuItem.Create(MailOperation.SetFlag)],
                _ => [MailOperationMenuItem.Create(MailOperation.SetFlag), MailOperationMenuItem.Create(MailOperation.ClearFlag)]
            };
            operationList.AddRange(flagsOperations);
        }

        AddSnoozeActions(operationList, selectedItems, isSecondary: false);
        AddFollowUpActions(operationList, selectedItems, isSecondary: false);

        if (!isDraftOrSent)
            AddIgnoreAction(operationList, selectedItems, isSecondary: false);

        // Seperator
        operationList.Add(MailOperationMenuItem.Create(MailOperation.Seperator));

        // Junk folder
        if (isJunkFolder && !isPop3)
            operationList.Add(MailOperationMenuItem.Create(MailOperation.MarkAsNotJunk));
        else if (!isDraftOrSent && !isPop3)
            operationList.Add(MailOperationMenuItem.Create(MailOperation.MoveToJunk));

        AddBlockSenderAction(operationList, selectedItems, isSecondary: false);

        AddFocusedInboxActions(operationList, selectedItems);

        // Remove the separator if it's the last item remaining.
        // It's creating unpleasent UI glitch.

        if (operationList.LastOrDefault()?.Operation == MailOperation.Seperator)
            operationList.RemoveAt(operationList.Count - 1);

        return operationList;
    }
    public virtual IEnumerable<MailOperationMenuItem> GetMailItemRenderMenuActions(MailCopy mailItem, bool isDarkEditor)
    {
        var actionList = new List<MailOperationMenuItem>();

        bool isArchiveFolder = mailItem.AssignedFolder.RoleInMailbox == SpecialFolderType.Archive;

        // Add light/dark editor theme switch.
        if (isDarkEditor)
            actionList.Add(MailOperationMenuItem.Create(MailOperation.LightEditor));
        else
            actionList.Add(MailOperationMenuItem.Create(MailOperation.DarkEditor));

        actionList.Add(MailOperationMenuItem.Create(MailOperation.Seperator));

        // You can't do these to draft items.
        if (!mailItem.IsDraft)
        {
            // Reply
            actionList.Add(MailOperationMenuItem.Create(MailOperation.Reply));

            // Reply All
            actionList.Add(MailOperationMenuItem.Create(MailOperation.ReplyAll));

            // Forward
            actionList.Add(MailOperationMenuItem.Create(MailOperation.Forward));
        }

        // Archive - Unarchive
        if (isArchiveFolder)
            actionList.Add(MailOperationMenuItem.Create(MailOperation.UnArchive));
        else
            actionList.Add(MailOperationMenuItem.Create(MailOperation.Archive));

        // Delete
        actionList.Add(MailOperationMenuItem.Create(MailOperation.SoftDelete));

        // Flag - Clear Flag
        if (mailItem.IsFlagged)
            actionList.Add(MailOperationMenuItem.Create(MailOperation.ClearFlag));
        else
            actionList.Add(MailOperationMenuItem.Create(MailOperation.SetFlag));

        // Secondary items.

        // Read - Unread
        if (mailItem.IsRead)
            actionList.Add(MailOperationMenuItem.Create(MailOperation.MarkAsUnread, true, false));
        else
            actionList.Add(MailOperationMenuItem.Create(MailOperation.MarkAsRead, true, false));

        if (mailItem.AssignedFolder.RoleInMailbox == SpecialFolderType.Junk && mailItem.AssignedAccount?.ProviderType != MailProviderType.POP3)
            actionList.Add(MailOperationMenuItem.Create(MailOperation.MarkAsNotJunk, true, true));
        else if (!mailItem.IsDraft && mailItem.AssignedFolder.RoleInMailbox != SpecialFolderType.Sent && mailItem.AssignedAccount?.ProviderType != MailProviderType.POP3)
            actionList.Add(MailOperationMenuItem.Create(MailOperation.MoveToJunk, true, true));

        AddBlockSenderAction(actionList, new[] { mailItem }, isSecondary: true);

        AddSnoozeActions(actionList, new[] { mailItem }, isSecondary: true);
        AddFollowUpActions(actionList, new[] { mailItem }, isSecondary: true);

        if (!mailItem.IsDraft && mailItem.AssignedFolder?.RoleInMailbox is not (SpecialFolderType.Sent or SpecialFolderType.Draft))
            AddIgnoreAction(actionList, new[] { mailItem }, isSecondary: true);

        if (IsFocusedInboxMail(mailItem))
        {
            var moveOperation = mailItem.IsFocused ? MailOperation.MoveToOther : MailOperation.MoveToFocused;
            var alwaysMoveOperation = mailItem.IsFocused ? MailOperation.AlwaysMoveToOther : MailOperation.AlwaysMoveToFocused;

            actionList.Add(MailOperationMenuItem.Create(moveOperation, true, true));
            actionList.Add(MailOperationMenuItem.Create(alwaysMoveOperation, true, true));
        }

        return actionList;
    }

    /// <summary>
    /// Snooze for conversations that can come back to a folder, and Unsnooze when every selected conversation is
    /// snoozed. Offered only where the head can ask for the time.
    /// </summary>
    private void AddSnoozeActions(List<MailOperationMenuItem> operationList, IReadOnlyCollection<MailCopy> selectedItems, bool isSecondary)
    {
        if (capabilities?.MailTriage != true || snoozeService == null || selectedItems.Count == 0)
            return;

        // A conversation row also carries the user's own replies from Sent; the snooze is keyed by the conversation.
        var snoozable = selectedItems.Where(CanSnooze).ToList();
        if (snoozable.Count == 0)
            return;

        operationList.Add(MailOperationMenuItem.Create(MailOperation.Snooze, true, isSecondary));

        if (snoozable.All(item => snoozeService.Find(item) != null))
            operationList.Add(MailOperationMenuItem.Create(MailOperation.Unsnooze, true, isSecondary));
    }

    /// <summary>
    /// Remind me if no reply for the user's own sent mail, and Cancel reminder when every selected sent mail has one.
    /// Offered only where the head can ask for the time and notify; disabled for mail without a Message-ID to watch.
    /// </summary>
    private void AddFollowUpActions(List<MailOperationMenuItem> operationList, IReadOnlyCollection<MailCopy> selectedItems, bool isSecondary)
    {
        if (capabilities?.MailFollowUp != true || followUps == null || selectedItems.Count == 0)
            return;

        var sentMails = selectedItems
            .Where(item => !item.IsDraft
                && item.AssignedAccount is { } account
                && (item.AssignedFolder?.RoleInMailbox == SpecialFolderType.Sent || IsOwnMail(item, account))
                && item.AssignedFolder?.RoleInMailbox is not (SpecialFolderType.Draft or SpecialFolderType.Deleted or SpecialFolderType.Junk))
            .ToList();
        if (sentMails.Count == 0)
            return;

        operationList.Add(MailOperationMenuItem.Create(MailOperation.FollowUp, sentMails.Any(static item => !string.IsNullOrWhiteSpace(item.MessageId)), isSecondary));

        if (sentMails.All(item => followUps.Find(item) != null))
            operationList.Add(MailOperationMenuItem.Create(MailOperation.CancelFollowUp, true, isSecondary));
    }

    /// <summary>
    /// Ignore conversation, or Stop ignoring when every selected conversation is ignored. Offered only for accounts whose
    /// synchronizer runs Wino's rules on new mail, and disabled for mail without a conversation.
    /// </summary>
    private void AddIgnoreAction(List<MailOperationMenuItem> operationList, IReadOnlyCollection<MailCopy> selectedItems, bool isSecondary)
    {
        if (ignoredThreads == null || selectedItems.Count == 0)
            return;

        if (!selectedItems.All(item => item.AssignedAccount is { } account && providers.GetTraits(account.ProviderType).RunsLocalMailRules))
            return;

        var hasConversation = selectedItems.All(static item => !string.IsNullOrWhiteSpace(item.ThreadId));

        if (hasConversation && selectedItems.All(ignoredThreads.IsIgnored))
            operationList.Add(MailOperationMenuItem.Create(MailOperation.StopIgnoring, true, isSecondary));
        else
            operationList.Add(MailOperationMenuItem.Create(MailOperation.Ignore, hasConversation, isSecondary));
    }

    /// <summary>
    /// Block sender for mail from one sender who is not the user, or Unblock sender when that sender is blocked.
    /// Offered only where the head confirms the block and the account's synchronizer runs Wino's rules.
    /// </summary>
    private void AddBlockSenderAction(List<MailOperationMenuItem> operationList, IReadOnlyCollection<MailCopy> selectedItems, bool isSecondary)
    {
        if (capabilities?.MailTriage != true || senderBlocks == null || selectedItems.Count == 0)
            return;

        var account = selectedItems.First().AssignedAccount;
        if (account == null
            || selectedItems.Any(item => item.AssignedAccount?.Id != account.Id)
            || !providers.GetTraits(account.ProviderType).RunsLocalMailRules)
        {
            return;
        }

        // A conversation row also carries the user's own replies; the sender to block is the other party.
        var senders = selectedItems
            .Where(item => !IsOwnMail(item, account))
            .Select(static item => item.FromAddress?.Trim() ?? string.Empty)
            .Distinct(System.StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (senders.Count != 1)
            return;

        var sender = senders[0];

        if (senderBlocks.IsBlocked(account.Id, sender))
            operationList.Add(MailOperationMenuItem.Create(MailOperation.UnblockSender, true, isSecondary));
        else
            operationList.Add(MailOperationMenuItem.Create(MailOperation.BlockSender, sender.Length > 0, isSecondary));
    }

    private static bool IsOwnMail(MailCopy mail, MailAccount account)
        => mail.IsDraft
           || mail.AssignedFolder?.RoleInMailbox is SpecialFolderType.Sent or SpecialFolderType.Draft
           || (!string.IsNullOrWhiteSpace(account.Address)
               && string.Equals(mail.FromAddress?.Trim(), account.Address.Trim(), System.StringComparison.OrdinalIgnoreCase));

    private static bool CanSnooze(MailCopy mail)
        => mail != null
           && !mail.IsDraft
           && (!string.IsNullOrWhiteSpace(mail.ThreadId) || !string.IsNullOrWhiteSpace(mail.Id))
           && mail.AssignedFolder?.RoleInMailbox is not (SpecialFolderType.Draft or SpecialFolderType.Sent or SpecialFolderType.Deleted or SpecialFolderType.Junk);

    private static MailOperationMenuItem CreateQuickAction(MailOperation operation)
        => MailOperationMenuItem.Create(operation, placement: MailOperationMenuPlacement.QuickActions);

    private void AddFocusedInboxActions(List<MailOperationMenuItem> operationList, IReadOnlyCollection<MailCopy> selectedItems)
    {
        if (selectedItems.Count == 0 || !selectedItems.All(IsFocusedInboxMail))
            return;

        operationList.Add(MailOperationMenuItem.Create(MailOperation.Seperator));

        var allFocused = selectedItems.All(static item => item.IsFocused);
        var allOther = selectedItems.All(static item => !item.IsFocused);

        if (!allFocused)
            operationList.Add(MailOperationMenuItem.Create(MailOperation.MoveToFocused));

        if (!allOther)
            operationList.Add(MailOperationMenuItem.Create(MailOperation.MoveToOther));

        // An override is sender-specific, so expose the "Always" action only for one message.
        if (selectedItems.Count == 1)
        {
            operationList.Add(MailOperationMenuItem.Create(
                allFocused ? MailOperation.AlwaysMoveToOther : MailOperation.AlwaysMoveToFocused));
        }
    }

    private bool IsFocusedInboxMail(MailCopy mailItem)
        => mailItem?.AssignedAccount is { } account
           && providers.GetTraits(account.ProviderType).SupportsFocusedInbox
           && mailItem.AssignedFolder?.SpecialFolderType == SpecialFolderType.Inbox
           && !mailItem.IsDraft;

    #region Calendar items

    public IReadOnlyList<CalendarContextMenuItem> GetCalendarItemContextMenuItems(CalendarItem calendarItem)
    {
        if (calendarItem == null)
            return [];

        var items = new List<CalendarContextMenuItem>
        {
            new(new CalendarContextMenuAction(CalendarContextMenuActionType.Open, CalendarEventTargetType.Single), IsPrimary: true)
        };

        if (calendarItem.IsLocked)
        {
            items.Add(CreateRespondItem(calendarItem.IsRecurringChild));
        }
        else
        {
            items.Add(CreateShowAsItem(calendarItem.IsRecurringChild));
        }

        items.Add(CreateDeleteItem(calendarItem.IsRecurringChild));

        if (calendarItem.IsRecurringChild)
        {
            items.Add(new CalendarContextMenuItem(
                new CalendarContextMenuAction(CalendarContextMenuActionType.Open, CalendarEventTargetType.Series)));
        }

        if (CalendarJoinLinkResolver.TryGetEffectiveJoinUri(calendarItem, out _))
        {
            items.Add(new CalendarContextMenuItem(
                new CalendarContextMenuAction(CalendarContextMenuActionType.JoinOnline)));
        }

        items.Add(new CalendarContextMenuItem(
            new CalendarContextMenuAction(CalendarContextMenuActionType.CreateTask)));

        items.Add(new CalendarContextMenuItem(
            new CalendarContextMenuAction(CalendarContextMenuActionType.Copy)));

        return items;
    }

    private static CalendarContextMenuItem CreateDeleteItem(bool isRecurringChild)
        => isRecurringChild
            ? new CalendarContextMenuItem(
                new CalendarContextMenuAction(CalendarContextMenuActionType.Delete),
                IsPrimary: true,
                ChildItems:
                 [
                     CreateScopeLeaf(CalendarContextMenuActionType.Delete, CalendarEventTargetType.Single),
                     CreateScopeLeaf(CalendarContextMenuActionType.Delete, CalendarEventTargetType.Series)
                 ])
            : new CalendarContextMenuItem(
                new CalendarContextMenuAction(CalendarContextMenuActionType.Delete),
                IsPrimary: true);

    private static CalendarContextMenuItem CreateShowAsItem(bool isRecurringChild)
        => new(
            new CalendarContextMenuAction(CalendarContextMenuActionType.ShowAs),
            IsPrimary: true,
            ChildItems: isRecurringChild
                ? [CreateScopedShowAsMenu(CalendarEventTargetType.Single), CreateScopedShowAsMenu(CalendarEventTargetType.Series)]
                : CreateShowAsLeaves(CalendarEventTargetType.Single));

    private static CalendarContextMenuItem CreateRespondItem(bool isRecurringChild)
        => new(
            new CalendarContextMenuAction(CalendarContextMenuActionType.Respond),
            IsPrimary: true,
            ChildItems: isRecurringChild
                ? [CreateScopedResponseMenu(CalendarEventTargetType.Single), CreateScopedResponseMenu(CalendarEventTargetType.Series)]
                : CreateResponseLeaves(CalendarEventTargetType.Single));

    private static CalendarContextMenuItem CreateScopedShowAsMenu(CalendarEventTargetType targetType)
        => new(
            new CalendarContextMenuAction(CalendarContextMenuActionType.ShowAs, targetType),
            ChildItems: CreateShowAsLeaves(targetType));

    private static CalendarContextMenuItem CreateScopedResponseMenu(CalendarEventTargetType targetType)
        => new(
            new CalendarContextMenuAction(CalendarContextMenuActionType.Respond, targetType),
            ChildItems: CreateResponseLeaves(targetType));

    private static IReadOnlyList<CalendarContextMenuItem> CreateShowAsLeaves(CalendarEventTargetType targetType)
    {
        var items = new List<CalendarContextMenuItem>(CalendarItemActionOptions.ShowAsOptions.Count);

        foreach (var showAs in CalendarItemActionOptions.ShowAsOptions)
        {
            items.Add(new CalendarContextMenuItem(
                new CalendarContextMenuAction(CalendarContextMenuActionType.ShowAs, targetType, showAs)));
        }

        return items;
    }

    private static IReadOnlyList<CalendarContextMenuItem> CreateResponseLeaves(CalendarEventTargetType targetType)
    {
        var items = new List<CalendarContextMenuItem>(CalendarItemActionOptions.ResponseOptions.Count);

        foreach (var responseStatus in CalendarItemActionOptions.ResponseOptions)
        {
            items.Add(new CalendarContextMenuItem(
                new CalendarContextMenuAction(CalendarContextMenuActionType.Respond, targetType, ResponseStatus: responseStatus)));
        }

        return items;
    }

    private static CalendarContextMenuItem CreateScopeLeaf(CalendarContextMenuActionType actionType, CalendarEventTargetType targetType)
        => new(new CalendarContextMenuAction(actionType, targetType));

    #endregion
}
