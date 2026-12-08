using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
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
                case FolderOperation.ChangeVirtualFolderColor:
                    await ChangeVirtualFolderAppearanceAsync(virtualFolderId).ConfigureAwait(false);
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
                case FolderOperation.DeleteVirtualFolder:
                    var confirmed = await _dialogService.ShowConfirmationDialogAsync(
                        string.Format(Translator.VirtualFolders_DeleteMessage, virtualFolderMenuItem.FolderName),
                        Translator.VirtualFolders_DeleteTitle,
                        Translator.Buttons_Delete).ConfigureAwait(false);

                    if (confirmed)
                        await _virtualFolderService.DeleteAsync(virtualFolderId).ConfigureAwait(false);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Virtual folder operation {Operation} failed for {VirtualFolderId}.", operation, virtualFolderId);
        }
    }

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

    private async Task ChangeVirtualFolderAppearanceAsync(Guid virtualFolderId)
    {
        // The dialog is created on the calling UI thread, so this read keeps its context.
        var definition = await _virtualFolderService.GetAsync(virtualFolderId);

        if (definition == null)
            return;

        var folder = definition.Folder;
        var appearance = await _dialogService
            .ShowVirtualFolderAppearanceDialogAsync(new VirtualFolderAppearance(folder.Icon, folder.TextColorHex, folder.BackgroundColorHex), folder.Name)
            .ConfigureAwait(false);

        if (appearance == null)
            return;

        folder.Icon = appearance.Icon;
        folder.TextColorHex = appearance.TextColorHex;
        folder.BackgroundColorHex = appearance.BackgroundColorHex;

        await _virtualFolderService.SaveAsync(definition).ConfigureAwait(false);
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
                    SearchQuery: string.Empty)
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
