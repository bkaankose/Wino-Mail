using System;
using System.Collections.Generic;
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
            IAccountMenuItem accountMenuItem = null;
            await ExecuteUIThread(() => accountMenuItem = latestSelectedAccountMenuItem).ConfigureAwait(false);

            var accounts = accountMenuItem?.HoldingAccounts?.Where(account => account != null).ToList() ?? [];
            if (accounts.Count == 0) return;

            var snoozes = await _snoozeService.GetAsync(accounts.Select(account => account.Id)).ConfigureAwait(false);
            var nowUtc = DateTime.UtcNow;
            var count = snoozes
                .Where(snooze => !snooze.IsDue(nowUtc))
                .Select(snooze => $"{snooze.MailAccountId:N}:{snooze.ThreadId ?? snooze.MailCopyId}")
                .Distinct(StringComparer.Ordinal)
                .Count();

            ISnoozedMenuItem replacement = null;
            if (count > 0)
            {
                var folders = new List<IMailItemFolder>();
                foreach (var account in accounts)
                {
                    var accountFolders = await _folderService.GetFoldersAsync(account.Id).ConfigureAwait(false);
                    folders.AddRange(accountFolders.Where(folder => folder.IsSelectable
                        && folder.SpecialFolderType is not (SpecialFolderType.Deleted or SpecialFolderType.Junk or SpecialFolderType.Draft)));
                }

                replacement = accountMenuItem is MergedAccountMenuItem mergedAccountMenuItem
                    ? new MergedSnoozedMenuItem(mergedAccountMenuItem.Parameter, folders, count)
                    : new SnoozedMenuItem(accounts[0], folders, count, accountMenuItem);
            }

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
}
