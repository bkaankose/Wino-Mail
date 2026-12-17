#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.Controls.Core.ContextFlyout;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.MenuFlyouts;
using WinRT;

namespace Wino.Mail.WinUI.Styles.ShellMenu;

/// <summary>
/// View glue for the mail navigation pane templates: folder drag and drop, the folder
/// operation flyout and the account context menu. It lives with the templates instead of
/// the shell so the shell stays unaware of mail.
/// </summary>
public sealed partial class ShellMenuTemplates
{
    public ShellMenuTemplates()
    {
        InitializeComponent();
    }

    private void UngroupedCalendarCheckBoxTapped(object sender, TappedRoutedEventArgs e)
        => e.Handled = true;

    private static IMailShellClient MailClient
        => WinoApplication.Current.Services.GetRequiredService<IMailShellClient>();

    private static INavigationService NavigationService
        => WinoApplication.Current.Services.GetRequiredService<INavigationService>();

    #region Folder drag and drop

    private const string FolderDragMarker = "WinoFolderDrag";

    private readonly ShellDropFeedback _dropFeedback = new();

    private IBaseFolderMenuItem? _draggedFolder;

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void FolderDragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if ((sender as FrameworkElement)?.DataContext is not IBaseFolderMenuItem folder || !MailClient.CanDragFolder(folder))
        {
            args.Cancel = true;
            return;
        }

        _draggedFolder = folder;

        args.AllowedOperations = DataPackageOperation.Move;
        args.Data.RequestedOperation = DataPackageOperation.Move;
        args.Data.Properties.Title = folder.FolderName;
        args.Data.Properties.Add(FolderDragMarker, true);
        args.Data.SetText(folder.FolderName);
        args.DragUI.SetContentFromDataPackage();
    }

    private void FolderDropCompleted(UIElement sender, DropCompletedEventArgs args)
    {
        _draggedFolder = null;
        _dropFeedback.End();
    }

    /// <summary>The folder being dragged, when the drag over this element is a folder drag that started in the pane.</summary>
    private IBaseFolderMenuItem? GetDraggedFolder(DragEventArgs args)
        => _draggedFolder != null && args.DataView.Properties.ContainsKey(FolderDragMarker) ? _draggedFolder : null;

    // Child folder items live inside their parent's template, so drag events bubble to every ancestor folder.
    // The innermost folder handles them; otherwise the parent overrides the caption and moves the mails again.
    private void ItemDragEnterOnFolder(object sender, DragEventArgs e)
    {
        if (sender is not WinoNavigationViewItem container)
            return;

        e.Handled = true;
        UpdateFolderDragState(container, e);
    }

    private void ItemDragOverFolder(object sender, DragEventArgs e)
    {
        if (sender is not WinoNavigationViewItem container)
            return;

        e.Handled = true;
        UpdateFolderDragState(container, e);
    }

    private void UpdateFolderDragState(WinoNavigationViewItem container, DragEventArgs e)
    {
        _dropFeedback.Hover(container, e);

        if (container.DataContext is not IBaseFolderMenuItem targetFolder)
        {
            Refuse(container, e);
            return;
        }

        var canDrop = GetDraggedFolder(e) is { } draggedFolder
            ? MailClient.CanMoveFolder(draggedFolder, targetFolder)
            : CanContinueDragDrop(container, e);

        if (!canDrop)
        {
            Refuse(container, e);
            return;
        }

        _dropFeedback.Highlight(container);
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = string.Format(Translator.DragMoveToFolderCaption, targetFolder.FolderName);
    }

    private void Refuse(WinoNavigationViewItem container, DragEventArgs e)
    {
        _dropFeedback.ClearHighlight(container);
        e.AcceptedOperation = DataPackageOperation.None;
    }

    private void ItemDragLeaveFromFolder(object sender, DragEventArgs e)
    {
        if (sender is WinoNavigationViewItem leavingContainer)
        {
            _dropFeedback.Leave(leavingContainer);
        }
    }

    private async void ItemDroppedOnFolder(object sender, DragEventArgs e)
    {
        if (sender is not WinoNavigationViewItem droppedContainer)
            return;

        e.Handled = true;
        _dropFeedback.End();

        if (droppedContainer.DataContext is not IBaseFolderMenuItem targetFolder)
            return;

        var mailClient = MailClient;

        if (GetDraggedFolder(e) is { } draggedFolder)
        {
            _draggedFolder = null;

            if (!mailClient.CanMoveFolder(draggedFolder, targetFolder))
                return;

            e.AcceptedOperation = DataPackageOperation.Move;
            await mailClient.MoveFolderAsync(draggedFolder, targetFolder);
            return;
        }

        if (!CanContinueDragDrop(droppedContainer, e))
            return;

        if (e.DataView.Properties[nameof(MailDragPackage)] is not MailDragPackage dragPackage)
            return;

        e.AcceptedOperation = DataPackageOperation.Move;

        await mailClient.PerformMoveOperationAsync(mailClient.GetMailsToMove(targetFolder, ExtractMailCopies(dragPackage)), targetFolder);
    }

    private static bool CanContinueDragDrop(WinoNavigationViewItem interactingContainer, DragEventArgs args)
    {
        if (!args.DataView.Properties.ContainsKey(nameof(MailDragPackage)))
            return false;

        if (args.DataView.Properties[nameof(MailDragPackage)] is not MailDragPackage dragPackage ||
            !dragPackage.DraggingMails.Any())
        {
            return false;
        }

        if (interactingContainer.IsSelected)
            return false;

        if (interactingContainer.DataContext is not IBaseFolderMenuItem folderMenuItem || !folderMenuItem.IsMoveTarget)
            return false;

        return MailClient.GetMailsToMove(folderMenuItem, ExtractMailCopies(dragPackage)).Count > 0;
    }

    private void ItemDragOverAccount(object sender, DragEventArgs e)
    {
        if (sender is not WinoNavigationViewItem container)
            return;

        _dropFeedback.Hover(container, e);

        var canDrop = GetDraggedFolder(e) is { } draggedFolder
            ? container.DataContext is IAccountMenuItem targetAccount && MailClient.CanMoveFolderToTopLevel(draggedFolder, targetAccount)
            : GetMailsToMoveToAccount(container, e) is { Count: > 0 };

        if (!canDrop || container.DataContext is not AccountMenuItem account)
        {
            Refuse(container, e);
            return;
        }

        e.Handled = true;
        _dropFeedback.Highlight(container);
        e.AcceptedOperation = DataPackageOperation.Move;
        e.DragUIOverride.Caption = string.Format(Translator.DragMoveToFolderCaption, account.AccountName);
    }

    private async void ItemDroppedOnAccount(object sender, DragEventArgs e)
    {
        if (sender is not WinoNavigationViewItem container)
            return;

        _dropFeedback.End();

        if (container.DataContext is not AccountMenuItem account)
            return;

        if (GetDraggedFolder(e) is { } draggedFolder)
        {
            _draggedFolder = null;

            if (!MailClient.CanMoveFolderToTopLevel(draggedFolder, account))
                return;

            e.Handled = true;
            e.AcceptedOperation = DataPackageOperation.Move;

            await MailClient.MoveFolderAsync(draggedFolder, null);
            return;
        }

        if (GetMailsToMoveToAccount(container, e) is not { Count: > 0 } mails)
            return;

        e.Handled = true;
        e.AcceptedOperation = DataPackageOperation.Move;

        await MailClient.MoveMailsToAccountAsync(mails, account);
    }

    private static List<MailCopy>? GetMailsToMoveToAccount(WinoNavigationViewItem container, DragEventArgs args)
    {
        if (container.DataContext is not AccountMenuItem account ||
            !args.DataView.Properties.TryGetValue(nameof(MailDragPackage), out var package) ||
            package is not MailDragPackage dragPackage)
        {
            return null;
        }

        return MailClient.GetMailsToMoveToAccount(account, ExtractMailCopies(dragPackage));
    }

    private static IEnumerable<MailCopy> ExtractMailCopies(MailDragPackage dragPackage)
    {
        foreach (var item in dragPackage.DraggingMails)
        {
            if (item is MailCopy mailCopy)
            {
                yield return mailCopy;
            }
            else if (item is MailItemViewModel singleMailItemViewModel)
            {
                yield return singleMailItemViewModel.MailCopy;
            }
            else if (item is ThreadMailItemViewModel threadViewModel)
            {
                foreach (var threadMail in threadViewModel.ThreadEmails)
                {
                    yield return threadMail.MailCopy;
                }
            }
        }
    }

    #endregion

    #region Context menus

    private void AccountContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: IAccountNavigationMenuItem account } target)
            return;

        var items = new List<ContextFlyoutMenuEntry>
        {
            CreateContextCommand(
                Translator.AccountContextMenu_ManageAccountSettings,
                WinoIconGlyph.ManageAccounts,
                "AccountContextManageSettings",
                new RelayCommand(() => OpenAccountSettings(account)))
        };

        // A pending sign-in can only make Sync fail, so the menu offers the fix in its place.
        if (account.IsAttentionRequired)
        {
            items.Add(CreateContextCommand(
                Translator.Buttons_FixAccount,
                WinoIconGlyph.Warning,
                "AccountContextFixAccount",
                new AsyncRelayCommand(() => FixAccountAsync(account))));
        }
        else if (account.SupportsAccountSynchronization)
        {
            items.Add(CreateContextCommand(
                Translator.Buttons_Sync,
                WinoIconGlyph.Sync,
                "AccountContextSynchronize",
                new AsyncRelayCommand(account.SynchronizeAccountAsync)));
        }

        if (account is AccountMenuItem mailAccount && account.SupportsMailAccountActions)
        {
            items.Add(CreateContextCommand(
                Translator.AccountContextMenu_CreateFolder,
                WinoIconGlyph.CreateFolder,
                "AccountContextCreateFolder",
                new AsyncRelayCommand(() => MailClient.CreateRootFolderAsync(mailAccount))));

            items.Add(CreateMarkAccountInboxesAsReadCommand(mailAccount));
        }

        WinoContextFlyoutHelper.Show(target, args, items);
    }

    private void MergedAccountContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: MergedAccountMenuItem mergedAccount } target)
            return;

        WinoContextFlyoutHelper.Show(target, args, (ContextFlyoutMenuEntry[])
        [
            CreateMarkAccountInboxesAsReadCommand(mergedAccount)
        ]);
    }

    private static ContextFlyoutCommandEntry CreateMarkAccountInboxesAsReadCommand(IAccountMenuItem accountMenuItem)
        => CreateContextCommand(
            Translator.FolderOperation_MarkAllAsRead,
            WinoIconGlyph.MarkRead,
            "AccountContextMarkAllAsRead",
            new AsyncRelayCommand(() => MailClient.MarkAccountInboxesAsReadAsync(accountMenuItem)));

    private void ContactListContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ContactFilterViewModel contactList } target)
            return;

        if (!contactList.CanRenameOrDelete)
        {
            args.Handled = true;
            return;
        }

        var items = new List<ContextFlyoutMenuEntry>();
        if (contactList.IsCategory)
        {
            items.Add(CreateContextCommand(
                Translator.ContactsPage_NewCategory,
                WinoIconGlyph.New,
                "ContactsPaneNewCategory",
                contactList.NewCategoryCommand));
        }

        items.Add(CreateContextCommand(
            contactList.IsCategory ? Translator.Buttons_Edit : Translator.ContactList_Rename,
            WinoIconGlyph.Rename,
            "ContactsPaneRenameList",
            contactList.RenameListCommand));
        items.Add(CreateContextCommand(
            Translator.ContactsPage_Delete,
            WinoIconGlyph.Delete,
            "ContactsPaneDeleteList",
            contactList.DeleteListCommand,
            isDestructive: true,
            shortcut: new ContextFlyoutShortcut("Delete", "Delete")));

        WinoContextFlyoutHelper.Show(target, args, items);
    }

    private void ContactCategoriesContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: ContactCategoriesExpanderMenuItem expander } target ||
            expander.NewCategoryRequested is null)
        {
            return;
        }

        WinoContextFlyoutHelper.Show(target, args, (ContextFlyoutMenuEntry[])
        [
            CreateContextCommand(
                Translator.ContactsPage_NewCategory,
                WinoIconGlyph.New,
                "ContactsPaneNewCategory",
                new AsyncRelayCommand(expander.NewCategoryRequested))
        ]);
    }

    private void TaskGroupContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: AccountTaskListGroupMenuItem group } target)
            return;

        var items = new List<ContextFlyoutMenuEntry>();
        if (group.NewListRequested is not null)
        {
            items.Add(CreateContextCommand(
                Translator.ToDoPage_NewList,
                WinoIconGlyph.New,
                "ToDoGroupNewList",
                new AsyncRelayCommand(() => group.NewListRequested(group))));
        }

        if (group.IsEditable && group.RenameRequested is not null)
        {
            items.Add(CreateContextCommand(
                Translator.ToDoPage_RenameGroup,
                WinoIconGlyph.Rename,
                "ToDoGroupRename",
                new AsyncRelayCommand(() => group.RenameRequested(group))));
        }

        if (group.CanUngroup && group.UngroupRequested is not null)
        {
            items.Add(CreateContextCommand(
                Translator.ToDoPage_UngroupLists,
                WinoIconGlyph.Move,
                "ToDoGroupUngroupLists",
                new AsyncRelayCommand(() => group.UngroupRequested(group))));
        }

        if (group.CanDelete && group.DeleteRequested is not null)
        {
            items.Add(CreateContextCommand(
                Translator.ToDoPage_DeleteGroup,
                WinoIconGlyph.Delete,
                "ToDoGroupDelete",
                new AsyncRelayCommand(() => group.DeleteRequested(group)),
                isDestructive: true,
                shortcut: new ContextFlyoutShortcut("Delete", "Delete")));
        }

        WinoContextFlyoutHelper.Show(target, args, items);
    }

    private void TaskListContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: AccountTaskListMenuItem list } target)
            return;

        var items = new List<ContextFlyoutMenuEntry>();
        if (list.CanRename && list.RenameRequested is not null)
        {
            items.Add(CreateContextCommand(
                Translator.ToDoPage_RenameList,
                WinoIconGlyph.Rename,
                "ToDoListRename",
                new AsyncRelayCommand(() => list.RenameRequested(list))));
        }

        if (list.IsGrouped && list.RemoveFromGroupRequested is not null)
        {
            items.Add(CreateContextCommand(
                Translator.ToDoPage_RemoveFromGroup,
                WinoIconGlyph.Move,
                "ToDoListRemoveFromGroup",
                new AsyncRelayCommand(() => list.RemoveFromGroupRequested(list))));
        }

        if (list.CanMoveToGroup && list.MoveToGroupRequested is not null)
        {
            var destinations = list.AvailableGroups
                .Where(group => group.Id != list.Parameter.GroupId)
                .Select(group => (ContextFlyoutMenuEntry)CreateContextCommand(
                    group.Title,
                    WinoIconGlyph.Folder,
                    $"ToDoMoveToGroup_{group.Id:N}",
                    new AsyncRelayCommand(() => list.MoveToGroupRequested(list, group.Id))))
                .ToArray();

            if (destinations.Length > 0)
            {
                items.Add(new ContextFlyoutSubMenuEntry
                {
                    Text = Translator.ToDoPage_MoveToGroup,
                    Icon = CreateContextIcon(WinoIconGlyph.Move),
                    Items = destinations,
                    AutomationId = "ToDoListMoveToGroup"
                });
            }
        }

        if (list.CanDelete && list.DeleteRequested is not null)
        {
            items.Add(ContextFlyoutSeparatorEntry.Instance);
            items.Add(CreateContextCommand(
                Translator.ToDoPage_DeleteList,
                WinoIconGlyph.Delete,
                "ToDoListDelete",
                new AsyncRelayCommand(() => list.DeleteRequested(list)),
                isDestructive: true,
                shortcut: new ContextFlyoutShortcut("Delete", "Delete")));
        }

        WinoContextFlyoutHelper.Show(target, args, items);
    }

    private static ContextFlyoutCommandEntry CreateContextCommand(
        string text,
        WinoIconGlyph icon,
        string automationId,
        System.Windows.Input.ICommand command,
        bool isDestructive = false,
        ContextFlyoutShortcut? shortcut = null)
        => new()
        {
            Text = text,
            Icon = CreateContextIcon(icon),
            Command = command,
            IsEnabled = command.CanExecute(null),
            IsDestructive = isDestructive,
            Shortcut = shortcut,
            AutomationId = automationId
        };

    private static ContextFlyoutIcon? CreateContextIcon(WinoIconGlyph icon)
        => icon == WinoIconGlyph.None
            ? null
            : new ContextFlyoutIcon(WinoIconGlyphs.GetGlyph(icon));

    private static void OpenAccountSettings(IAccountNavigationMenuItem accountMenuItem)
    {
        NavigationService.ChangeApplicationMode(
            WinoApplicationMode.Settings,
            new ShellModeActivationContext
            {
                Parameter = new SettingsPageActivationContext(
                    WinoPage.ManageAccountsPage,
                    new AccountDetailsNavigationContext(accountMenuItem.Account.Id, accountMenuItem.AccountDetailsTab)),
                SuppressStartupFlows = true
            });
    }

    private async void MenuItemContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not WinoNavigationViewItem menuItem ||
            menuItem.DataContext is not IBaseFolderMenuItem baseFolderMenuItem)
        {
            return;
        }

        // The view model offers actions for selectable folders and for the node of a shared mailbox, nothing else.
        var mailClient = MailClient;
        var actions = mailClient.GetFolderContextMenuActions(baseFolderMenuItem);

        if (actions == null)
            return;

        args.Handled = true;

        // Shift+F10 and the Menu key have no pointer position; the menu then opens below the folder's leading edge.
        var position = args.TryGetPosition(sender, out var pointerPosition)
            ? pointerPosition
            : new Point(0, menuItem.ActualHeight);

        var isSharedMailboxNode = baseFolderMenuItem.HandlingFolders?.FirstOrDefault()?.IsSharedMailboxContainer == true;
        var completionSource = new TaskCompletionSource<FolderOperationMenuItem>();
        var flyout = new FolderOperationFlyout(actions, completionSource, isSharedMailboxNode);

        flyout.ShowAt(menuItem, WinoContextFlyoutHelper.CreatePointerAlignedOptions(position));

        var operation = await completionSource.Task;
        flyout.Dispose();

        if (operation != null)
        {
            await mailClient.PerformFolderOperationAsync(operation.Operation, baseFolderMenuItem);
        }
    }

    /// <summary>
    /// The Fix button on the shared account row. Mail, calendar, contacts and To Do rows all
    /// run the mail shell's fix, so every mode signs in again or opens the server settings the
    /// same way.
    /// </summary>
    private async void AttentionIconClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: IAccountNavigationMenuItem accountMenuItem })
            return;

        await FixAccountAsync(accountMenuItem);
    }

    private static Task FixAccountAsync(IAccountNavigationMenuItem accountMenuItem)
        => accountMenuItem.Account is { } account
            ? MailClient.HandleAccountAttentionAsync(account)
            : Task.CompletedTask;

    #endregion

    private IMenuItem? _draggedItem;

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static T? MenuItem<T>(object sender) where T : class, IMenuItem
        => (sender as FrameworkElement)?.Tag as T ?? (sender as FrameworkElement)?.DataContext as T;

    private async void NewGroup_Click(object sender, RoutedEventArgs e)
    {
        if (MenuItem<NewTaskListMenuItem>(sender) is { NewGroupRequested: not null } item)
            await item.NewGroupRequested();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void ShellItem_DragStarting(UIElement sender, DragStartingEventArgs args)
    {
        _draggedItem = (sender as FrameworkElement)?.DataContext as AccountTaskListMenuItem;
        if (_draggedItem is not AccountTaskListMenuItem { CanMoveToGroup: true } list)
        {
            args.Cancel = true;
            return;
        }

        args.AllowedOperations = DataPackageOperation.Move;
        args.Data.RequestedOperation = DataPackageOperation.Move;
        args.Data.Properties.Title = list.Title;
        args.Data.SetText(list.Title);
        args.DragUI.SetContentFromDataPackage();
    }

    private void ShellItem_DragEnter(object sender, DragEventArgs e)
    {
        if (CanAcceptDrop(sender, e))
            SetDropTargetState(sender, true);
    }

    private void ShellItem_DragLeave(object sender, DragEventArgs e)
        => SetDropTargetState(sender, false);

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private bool CanAcceptDrop(object sender, DragEventArgs e)
    {
        var target = (sender as FrameworkElement)?.DataContext as AccountTaskListGroupMenuItem;
        var source = GetDraggedList();
        return source is not null && target is not null && SameAccount(source, target) && CanDropOnTarget(source, target);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void ShellItem_DragOver(object sender, DragEventArgs e)
    {
        if (CanAcceptDrop(sender, e))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = ((sender as FrameworkElement)?.DataContext as AccountTaskListGroupMenuItem)?.Title;
            e.DragUIOverride.IsCaptionVisible = true;
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private async void ShellItem_Drop(object sender, DragEventArgs e)
    {
        var target = (sender as FrameworkElement)?.DataContext as AccountTaskListGroupMenuItem;
        var source = GetDraggedList();
        SetDropTargetState(sender, false);
        _draggedItem = null;
        if (source is null || target is null || !SameAccount(source, target) || !CanDropOnTarget(source, target))
            return;

        if (target.DropRequested is not null)
            await target.DropRequested(source, target, false);
    }

    private AccountTaskListMenuItem? GetDraggedList()
        => _draggedItem as AccountTaskListMenuItem;

    private static void SetDropTargetState(object sender, bool value)
    {
        if (sender is WinoNavigationViewItem item)
            item.IsDraggingItemOver = value;
    }

    private static bool SameAccount(IMenuItem first, IMenuItem second)
        => GetAccountId(first) is { } accountId && accountId == GetAccountId(second);

    private static bool CanDropOnTarget(IMenuItem source, IMenuItem target)
        => source is AccountTaskListMenuItem { CanMoveToGroup: true } list &&
           target is AccountTaskListGroupMenuItem group &&
           list.Parameter.GroupId != group.Parameter.Id;

    private static Guid? GetAccountId(IMenuItem item) => item switch
    {
        AccountTaskListGroupMenuItem group => group.Parameter.MailAccountId,
        AccountTaskListMenuItem list => list.Parameter.MailAccountId,
        _ => null
    };
}
