using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels;

/// <summary>The Snoozed pane entry: shown after the root folders while the loaded account or group has a snooze.</summary>
public partial class MailAppShellViewModel
{
    private readonly IMailSnoozeService _snoozeService;
    private readonly SemaphoreSlim _snoozedMenuItemLock = new(1, 1);

    public async void Receive(MailSnoozeChanged message)
    {
        try
        {
            await RefreshSnoozedMenuItemAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not refresh the Snoozed pane entry.");
        }
    }

    private async Task RefreshSnoozedMenuItemAsync()
    {
        if (_snoozeService == null) return;

        await _snoozedMenuItemLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_isTreeMenu)
            {
                await RefreshTreeSnoozedMenuItemsAsync().ConfigureAwait(false);
                return;
            }

            IAccountMenuItem accountMenuItem = null;
            await ExecuteUIThread(() => accountMenuItem = latestSelectedAccountMenuItem).ConfigureAwait(false);

            var (count, replacement) = await CreateSnoozedMenuItemAsync(accountMenuItem).ConfigureAwait(false);
            if (count < 0) return;

            ISnoozedMenuItem removed = null;
            var wasSelected = false;
            await ExecuteUIThread(() =>
            {
                if (!ReferenceEquals(accountMenuItem, latestSelectedAccountMenuItem)) return;

                removed = MenuItems.UpdateSnoozedMenuItem(replacement, count);
                wasSelected = removed != null && ReferenceEquals(SelectedMenuItem, removed);
            }).ConfigureAwait(false);

            // The Snoozed view emptied; the account's Inbox takes its place.
            if (wasSelected)
                await NavigateInboxAsync(accountMenuItem).ConfigureAwait(false);
        }
        finally
        {
            _snoozedMenuItemLock.Release();
        }
    }

    /// <summary>In the tree every account and combined group shows its own Snoozed entry inside its folders.</summary>
    private async Task RefreshTreeSnoozedMenuItemsAsync()
    {
        var nodes = new List<(IAccountMenuItem Owner, ObservableCollection<IMenuItem> Folders)>();

        await ExecuteUIThread(() =>
        {
            foreach (var item in MenuItems.GetAccountAreaItems())
            {
                if (item is AccountMenuItem { IsTreeNode: true } treeAccount)
                {
                    nodes.Add((treeAccount, treeAccount.TreeItems));
                }
                else if (item is MergedAccountMenuItem mergedAccount)
                {
                    if (mergedAccount.SubMenuItems.OfType<MergedAccountFolderMenuItem>().Any())
                        nodes.Add((mergedAccount, mergedAccount.SubMenuItems));

                    foreach (var memberAccount in mergedAccount.SubMenuItems.OfType<AccountMenuItem>().Where(static account => account.IsTreeNode))
                    {
                        nodes.Add((memberAccount, memberAccount.TreeItems));
                    }
                }
            }
        }).ConfigureAwait(false);

        foreach (var (owner, folders) in nodes)
        {
            var (count, replacement) = await CreateSnoozedMenuItemAsync(owner).ConfigureAwait(false);
            if (count < 0) continue;

            ISnoozedMenuItem removed = null;
            var wasSelected = false;
            await ExecuteUIThread(() =>
            {
                if (!_isTreeMenu) return;

                removed = MenuItems.UpdateSnoozedMenuItem(replacement, count, folders);
                wasSelected = removed != null && ReferenceEquals(SelectedMenuItem, removed);
            }).ConfigureAwait(false);

            if (wasSelected)
                await NavigateInboxAsync(owner).ConfigureAwait(false);
        }
    }

    /// <summary>The number of snoozed conversations of the entry's accounts and, when there are any, a Snoozed entry; -1 when it has no accounts.</summary>
    private async Task<(int Count, ISnoozedMenuItem Replacement)> CreateSnoozedMenuItemAsync(IAccountMenuItem accountMenuItem)
    {
        var accounts = accountMenuItem?.HoldingAccounts?.Where(account => account != null).ToList() ?? [];
        if (accounts.Count == 0) return (-1, null);

        var snoozes = await _snoozeService.GetAsync(accounts.Select(account => account.Id)).ConfigureAwait(false);
        var nowUtc = DateTime.UtcNow;
        var count = snoozes
            .Where(snooze => !snooze.IsDue(nowUtc))
            .Select(snooze => $"{snooze.MailAccountId:N}:{snooze.ThreadId ?? snooze.MailCopyId}")
            .Distinct(StringComparer.Ordinal)
            .Count();

        if (count == 0) return (0, null);

        var folders = new List<IMailItemFolder>();
        foreach (var account in accounts)
        {
            var accountFolders = await _folderService.GetFoldersAsync(account.Id).ConfigureAwait(false);
            folders.AddRange(accountFolders.Where(folder => folder.IsSelectable
                && folder.SpecialFolderType is not (SpecialFolderType.Deleted or SpecialFolderType.Junk or SpecialFolderType.Draft)));
        }

        ISnoozedMenuItem replacement = accountMenuItem is MergedAccountMenuItem mergedAccountMenuItem
            ? new MergedSnoozedMenuItem(mergedAccountMenuItem.Parameter, folders, count, _isTreeMenu ? mergedAccountMenuItem : null)
            : new SnoozedMenuItem(accounts[0], folders, count, accountMenuItem);

        return (count, replacement);
    }
}
