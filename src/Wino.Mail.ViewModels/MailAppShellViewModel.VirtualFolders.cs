using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels;

/// <summary>Virtual folders in the Mail pane: their entries, counts and context actions.</summary>
public partial class MailAppShellViewModel
{
    /// <summary>The virtual folders of the last menu build, in their shared order.</summary>
    private IReadOnlyList<ResolvedVirtualFolder> _virtualFolders = [];

    private async Task<IReadOnlyList<ResolvedVirtualFolder>> LoadVirtualFoldersAsync()
    {
        try
        {
            var definitions = await _virtualFolderService.GetAllAsync().ConfigureAwait(false);
            var resolutions = await _virtualFolderService.ResolveAllAsync(definitions).ConfigureAwait(false);

            var virtualFolders = definitions
                .Select(definition => new ResolvedVirtualFolder(
                    definition,
                    resolutions.TryGetValue(definition.Folder.Id, out var resolution) ? resolution : VirtualFolderResolution.Empty))
                .ToList();

            _virtualFolders = virtualFolders;
            return virtualFolders;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not load the virtual folders for the Mail pane.");
            return _virtualFolders;
        }
    }

    /// <summary>The tree's top block: every virtual folder that no account placed in its own folder list.</summary>
    private static List<IMenuItem> CreateTreeVirtualFolderBlock(IReadOnlyList<ResolvedVirtualFolder> virtualFolders)
        => virtualFolders
            .Where(entry => !entry.Definition.AccountStates.Any(state => state.IsInFolderList &&
                                                                         !state.IsHidden &&
                                                                         entry.Resolution.AccountIds.Contains(state.AccountId)))
            .Select(entry => (IMenuItem)new VirtualFolderMenuItem(entry.Definition, entry.Resolution))
            .ToList();

    /// <summary>
    /// Opens the virtual folder chosen as the startup item. False when it was deleted, or when no account shows it.
    /// </summary>
    private async Task<bool> TryNavigateToStartupVirtualFolderAsync(Guid virtualFolderId)
    {
        var virtualFolders = await LoadVirtualFoldersAsync().ConfigureAwait(false);
        var virtualFolder = virtualFolders.FirstOrDefault(entry => entry.Definition.Folder.Id == virtualFolderId);

        if (virtualFolder == null)
            return false;

        IAccountMenuItem accountMenuItem = null;
        VirtualFolderMenuItem virtualFolderMenuItem = null;

        await ExecuteUIThread(() =>
        {
            if (_isTreeMenu)
            {
                virtualFolderMenuItem = MenuItems.GetVirtualFolderMenuItems().FirstOrDefault(item => item.VirtualFolderId == virtualFolderId);
                accountMenuItem = FindOwningAccountMenuItem(virtualFolderMenuItem);
            }

            accountMenuItem ??= MenuItems.GetAccountAreaItems().OfType<IAccountMenuItem>().FirstOrDefault(item => ShowsVirtualFolder(item, virtualFolder));
        }).ConfigureAwait(false);

        if (accountMenuItem == null)
            return false;

        if (_isTreeMenu)
        {
            // A virtual folder above the accounts needs a loaded account for new mail, but no expanded one.
            await ExecuteUIThread(() =>
            {
                SetLoadedAccount(accountMenuItem);

                if (FindOwningAccountMenuItem(virtualFolderMenuItem) is { } owningAccountMenuItem)
                    RevealTreeAccount(owningAccountMenuItem);
            }).ConfigureAwait(false);
        }
        else
        {
            await ChangeLoadedAccountAsync(accountMenuItem, navigateInbox: false).ConfigureAwait(false);
            await ExecuteUIThread(() =>
                virtualFolderMenuItem = MenuItems.GetVirtualFolderMenuItems().FirstOrDefault(item => item.VirtualFolderId == virtualFolderId))
                .ConfigureAwait(false);
        }

        if (virtualFolderMenuItem == null)
            return false;

        await NavigateFolderAsync(virtualFolderMenuItem).ConfigureAwait(false);
        return true;
    }

    /// <summary>Whether the folder list of <paramref name="accountMenuItem"/> has the virtual folder. A combined group ignores what one member hides.</summary>
    private bool ShowsVirtualFolder(IAccountMenuItem accountMenuItem, ResolvedVirtualFolder virtualFolder)
        => accountMenuItem.HoldingAccounts?.Any(account =>
            virtualFolder.Resolution.AccountIds.Contains(account.Id) &&
            (_isTreeMenu || accountMenuItem is IMergedAccountMenuItem || virtualFolder.Definition.GetAccountState(account.Id) is not { IsHidden: true })) == true;

    /// <summary>
    /// The account whose folder list holds <paramref name="virtualFolderMenuItem"/>, when that is one account the
    /// virtual folder draws from. Placement and hiding apply only there.
    /// </summary>
    private Guid? GetVirtualFolderAccountId(VirtualFolderMenuItem virtualFolderMenuItem)
    {
        var owner = virtualFolderMenuItem.ParentMenuItem as AccountMenuItem;

        if (owner == null && !_isTreeMenu)
            owner = latestSelectedAccountMenuItem as AccountMenuItem;

        return owner != null && virtualFolderMenuItem.AccountIds.Contains(owner.AccountId) ? owner.AccountId : null;
    }

    private IEnumerable<FolderOperationMenuItem> GetVirtualFolderContextMenuActions(VirtualFolderMenuItem virtualFolderMenuItem)
    {
        var accountId = GetVirtualFolderAccountId(virtualFolderMenuItem);
        var isInAccountList = accountId is Guid id && virtualFolderMenuItem.Definition.GetAccountState(id) is { IsInFolderList: true };
        var order = _virtualFolders.Select(entry => entry.Definition.Folder.Id).ToList();
        var index = order.IndexOf(virtualFolderMenuItem.VirtualFolderId);

        return _contextMenuItemService.GetVirtualFolderContextMenuActions(
            hasAccount: accountId.HasValue,
            isInAccountList,
            canMoveUp: index > 0,
            canMoveDown: index >= 0 && index < order.Count - 1);
    }

    private async Task PerformVirtualFolderOperationAsync(FolderOperation operation, VirtualFolderMenuItem virtualFolderMenuItem)
    {
        var virtualFolderId = virtualFolderMenuItem.VirtualFolderId;

        try
        {
            switch (operation)
            {
                case FolderOperation.EditVirtualFolder:
                    VirtualFolderNavigation.OpenEditor(NavigationService, virtualFolderMenuItem.FolderName, virtualFolderId, GetVirtualFolderAccountId(virtualFolderMenuItem));
                    break;
                case FolderOperation.MoveVirtualFolderUp:
                case FolderOperation.MoveVirtualFolderDown:
                    await MoveVirtualFolderAsync(virtualFolderId, operation == FolderOperation.MoveVirtualFolderUp ? -1 : 1).ConfigureAwait(false);
                    break;
                case FolderOperation.ShowVirtualFolderInAccountList:
                    if (GetVirtualFolderAccountId(virtualFolderMenuItem) is Guid showAccountId)
                    {
                        var pinnedIndex = await ReadOnUIThreadAsync(() => CountPinnedEntries(showAccountId)).ConfigureAwait(false);
                        await _virtualFolderService.SetAccountStateAsync(virtualFolderId, showAccountId, isHidden: false, isInFolderList: true, pinnedIndex).ConfigureAwait(false);
                    }
                    break;
                case FolderOperation.MoveVirtualFolderBack:
                    if (GetVirtualFolderAccountId(virtualFolderMenuItem) is Guid backAccountId)
                        await _virtualFolderService.SetAccountStateAsync(virtualFolderId, backAccountId, isHidden: false, isInFolderList: false, 0).ConfigureAwait(false);
                    break;
                case FolderOperation.HideVirtualFolderInAccount:
                    if (GetVirtualFolderAccountId(virtualFolderMenuItem) is Guid hideAccountId)
                        await _virtualFolderService.SetAccountStateAsync(virtualFolderId, hideAccountId, isHidden: true, isInFolderList: false, 0).ConfigureAwait(false);
                    break;
                case FolderOperation.MarkAllAsRead:
                case FolderOperation.ArchiveAllMail:
                case FolderOperation.DeleteAllMail:
                    await RunVirtualFolderMailOperationAsync(operation, virtualFolderMenuItem).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Virtual folder operation {Operation} failed for {VirtualFolderId}.", operation, virtualFolderId);
        }
    }

    /// <summary>
    /// Mark all as read, Archive all and Delete all on a virtual folder: they act on every mail the virtual folder shows,
    /// in all of its accounts and folders, through the normal mail requests. Each account is queued on its own, so an
    /// account without an Archive or Trash folder does not stop the others.
    /// </summary>
    private async Task RunVirtualFolderMailOperationAsync(FolderOperation operation, VirtualFolderMenuItem virtualFolderMenuItem)
    {
        var filter = operation == FolderOperation.MarkAllAsRead ? FilterOptionType.Unread : FilterOptionType.All;
        // Stays on the UI thread: the confirmation dialogs below must be created there.
        var mails = await FetchVirtualFolderMailsAsync(virtualFolderMenuItem, filter);

        MailOperation mailOperation;
        var ignoreHardDeleteProtection = false;

        switch (operation)
        {
            case FolderOperation.MarkAllAsRead:
                mails = mails.Where(static mail => !mail.IsRead).ToList();
                if (mails.Count == 0) return;
                mailOperation = MailOperation.MarkAsRead;
                break;
            case FolderOperation.ArchiveAllMail:
                mails = mails.Where(static mail => mail.AssignedFolder?.RoleInMailbox != SpecialFolderType.Archive).ToList();
                if (mails.Count == 0) return;
                if (!await _dialogService.ShowConfirmationDialogAsync(
                        string.Format(Translator.VirtualFolders_ArchiveAllMessage, mails.Count, virtualFolderMenuItem.FolderName),
                        Translator.VirtualFolders_ArchiveAllTitle,
                        Translator.FolderOperation_ArchiveAllMail))
                    return;
                mailOperation = MailOperation.Archive;
                break;
            case FolderOperation.DeleteAllMail:
                if (mails.Count == 0) return;
                var permanentCount = mails.Count(WinoRequestProcessor.DeletesPermanently);
                var question = permanentCount > 0
                    ? string.Format(Translator.VirtualFolders_DeleteAllPermanentMessage, mails.Count, virtualFolderMenuItem.FolderName, permanentCount)
                    : string.Format(Translator.VirtualFolders_DeleteAllMessage, mails.Count, virtualFolderMenuItem.FolderName);
                if (!await _dialogService.ShowConfirmationDialogAsync(question, Translator.VirtualFolders_DeleteAllTitle, Translator.FolderOperation_DeleteAllMail))
                    return;
                mailOperation = MailOperation.SoftDelete;
                // The question above already named the mail that is deleted permanently.
                ignoreHardDeleteProtection = true;
                break;
            default:
                return;
        }

        foreach (var accountMails in mails.GroupBy(static mail => mail.AssignedAccount?.Id ?? Guid.Empty))
        {
            if (accountMails.Key == Guid.Empty)
                continue;

            await _requestCoordinator.ExecuteMailOperationAsync(
                new MailOperationPreperationRequest(mailOperation, accountMails.ToList(), ignoreHardDeleteProtection: ignoreHardDeleteProtection));
        }
    }

    /// <summary>Every mail the virtual folder lists, one mail per row (no conversations), read page by page.</summary>
    private async Task<List<MailCopy>> FetchVirtualFolderMailsAsync(VirtualFolderMenuItem virtualFolderMenuItem, FilterOptionType filter)
    {
        var options = new MailListInitializationOptions(
            virtualFolderMenuItem.HandlingFolders.ToList(),
            filter,
            SortingOptionType.ReceiveDate,
            CreateThreads: false,
            IsFocusedOnly: null,
            SearchQuery: string.Empty,
            Take: VirtualFolderBulkPageSize)
        {
            VirtualFolder = virtualFolderMenuItem.Query
        };

        var mails = new List<MailCopy>();
        var seen = new HashSet<Guid>();
        MailFetchCursor cursor = null;

        while (true)
        {
            var page = await _mailService.FetchMailPageAsync(options, cursor).ConfigureAwait(false);

            foreach (var mail in page.Items)
            {
                if (mail != null && seen.Add(mail.UniqueId))
                    mails.Add(mail);
            }

            if (!page.HasMore || page.NextCursor == null || ReferenceEquals(page.NextCursor, cursor))
                break;

            cursor = page.NextCursor;
        }

        return mails;
    }

    private const int VirtualFolderBulkPageSize = 500;

    private Task<T> ReadOnUIThreadAsync<T>(Func<T> function)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = ExecuteUIThread(() =>
        {
            try
            {
                completion.TrySetResult(function());
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });

        return completion.Task;
    }

    /// <summary>The number of entries in the account's pinned list, real folders and placed virtual folders: the end of that list.</summary>
    private int CountPinnedEntries(Guid accountId)
    {
        IEnumerable<IMenuItem> folderList = MenuItems.GetSpecificAccountMenuItem(accountId) is { IsTreeNode: true } treeAccount
            ? treeAccount.TreeItems
            : MenuItems;

        return folderList.Count(item => item is FolderMenuItem { Parameter.Id: var id } && id != Guid.Empty ||
                                        item is VirtualFolderMenuItem placed && placed.Definition.GetAccountState(accountId) is { IsInFolderList: true });
    }

    private async Task MoveVirtualFolderAsync(Guid virtualFolderId, int offset)
    {
        var order = (await _virtualFolderService.GetAllAsync().ConfigureAwait(false)).Select(definition => definition.Folder.Id).ToList();
        var index = order.IndexOf(virtualFolderId);
        var target = index + offset;

        if (index < 0 || target < 0 || target >= order.Count)
            return;

        (order[index], order[target]) = (order[target], order[index]);
        await _virtualFolderService.UpdateOrderAsync(order).ConfigureAwait(false);
    }

    /// <summary>
    /// Display-only unread counts of the virtual folders. They never reach account or group totals, the unread badge,
    /// tiles or notifications.
    /// </summary>
    private async Task UpdateVirtualFolderUnreadCountsAsync()
    {
        List<VirtualFolderMenuItem> menuItems = [];
        await ExecuteUIThread(() => menuItems = MenuItems?.GetVirtualFolderMenuItems() ?? []).ConfigureAwait(false);

        if (menuItems.Count == 0)
            return;

        var counts = new Dictionary<Guid, int>();

        foreach (var menuItem in menuItems)
        {
            if (counts.ContainsKey(menuItem.VirtualFolderId))
                continue;

            try
            {
                var options = new MailListInitializationOptions(
                    menuItem.HandlingFolders.ToList(),
                    FilterOptionType.Unread,
                    SortingOptionType.ReceiveDate,
                    CreateThreads: false,
                    IsFocusedOnly: null,
                    SearchQuery: string.Empty,
                    DeduplicateByServerId: true)
                {
                    VirtualFolder = menuItem.Query
                };

                counts[menuItem.VirtualFolderId] = await _mailService.CountMailsAsync(options).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not count the unread mail of virtual folder {VirtualFolderId}.", menuItem.VirtualFolderId);
                counts[menuItem.VirtualFolderId] = 0;
            }
        }

        await ExecuteUIThread(() =>
        {
            foreach (var menuItem in menuItems)
            {
                menuItem.UnreadItemCount = counts.GetValueOrDefault(menuItem.VirtualFolderId);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Rebuilds the entries after a virtual folder changed. An open virtual folder is opened again so its list uses the
    /// new definition; a deleted one gives way to the Inbox.
    /// </summary>
    public async void Receive(VirtualFoldersChanged message)
    {
        if (MenuItems == null)
            return;

        try
        {
            Guid? selectedVirtualFolderId = null;
            Guid? selectedFolderId = null;
            IAccountMenuItem loadedAccountMenuItem = null;

            await ExecuteUIThread(() =>
            {
                loadedAccountMenuItem = latestSelectedAccountMenuItem;

                if (SelectedMenuItem is VirtualFolderMenuItem selectedVirtualFolder)
                    selectedVirtualFolderId = selectedVirtualFolder.VirtualFolderId;
                else
                    selectedFolderId = (SelectedMenuItem as IBaseFolderMenuItem)?.HandlingFolders?.FirstOrDefault()?.Id;
            }).ConfigureAwait(false);

            if (_isTreeMenu)
            {
                await RecreateMenuItemsAsync().ConfigureAwait(false);
                await RestoreSelectedAccountAfterMenuRefreshAsync(false, selectedFolderId, selectedVirtualFolderId).ConfigureAwait(false);
                return;
            }

            if (loadedAccountMenuItem == null)
                return;

            var virtualFolders = await LoadVirtualFoldersAsync().ConfigureAwait(false);
            var folders = await MailFolderMenuBuilder
                .BuildAsync(_folderService, loadedAccountMenuItem, virtualFolders: virtualFolders)
                .ConfigureAwait(false);

            await ExecuteUIThread(() => MenuItems.ReplaceFolders(folders, keepExpansion: true)).ConfigureAwait(false);
            await RefreshSnoozedMenuItemAsync().ConfigureAwait(false);
            await UpdateUnreadItemCountAsync().ConfigureAwait(false);

            IBaseFolderMenuItem reselected = null;

            await ExecuteUIThread(() =>
            {
                if (selectedVirtualFolderId is Guid virtualFolderId)
                {
                    var candidates = MenuItems.GetVirtualFolderMenuItems().Where(item => item.VirtualFolderId == virtualFolderId).ToList();
                    reselected = candidates.FirstOrDefault(item => ReferenceEquals(item.ParentMenuItem, latestSelectedAccountMenuItem)) ?? candidates.FirstOrDefault();
                }
                else if (selectedFolderId is Guid folderId)
                {
                    MenuItems.TryGetFolderMenuItem(folderId, out reselected);
                }
            }).ConfigureAwait(false);

            if (reselected != null)
            {
                await NavigateFolderAsync(reselected).ConfigureAwait(false);
            }
            else if (latestSelectedAccountMenuItem is { } accountMenuItem)
            {
                await NavigateInboxAsync(accountMenuItem).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not refresh the Mail pane after the virtual folders changed.");
        }
    }
}
