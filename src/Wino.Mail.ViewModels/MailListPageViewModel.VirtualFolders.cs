using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels;

/// <summary>
/// A virtual folder open in the list: its folders are resolved again when it opens, its conditions decide which new
/// mail joins the list, and it synchronizes the accounts of its folders. Mail that stops matching stays until the
/// folder is left.
/// </summary>
public partial class MailListPageViewModel
{
    private readonly IVirtualFolderService _virtualFolderService;

    /// <summary>The number of accounts a grouped synchronization of a virtual folder waits for.</summary>
    private int expectedTrackingSynchronizationCount;

    public VirtualFolderMenuItem ActiveVirtualFolder => ActiveFolder as VirtualFolderMenuItem;

    public bool IsVirtualFolderView => ActiveFolder is VirtualFolderMenuItem;

    /// <summary>The search scope choice does not apply in a virtual folder: search runs over its results.</summary>
    public bool IsSearchScopeSelectable => !IsVirtualFolderView;

    public bool IsVirtualFolderEmptyDescriptionVisible => IsVirtualFolderView && IsFolderEmpty;

    [ObservableProperty]
    public partial string VirtualFolderSubtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VirtualFolderDescription { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsVirtualFolderSourceMissing { get; set; }

    [ObservableProperty]
    public partial string VirtualFolderMissingSourceMessage { get; set; } = string.Empty;

    private AccountNicknamePosition GetVirtualFolderNicknamePosition()
        => PreferencesService.AccountNicknamePosition == AccountNicknamePosition.None
            ? AccountNicknamePosition.Right
            : PreferencesService.AccountNicknamePosition;

    /// <summary>Resolves the folders of a virtual folder that is being opened, so folders named by it are current.</summary>
    private async Task ResolveVirtualFolderAsync(IBaseFolderMenuItem folder)
    {
        if (folder is not VirtualFolderMenuItem virtualFolder)
            return;

        try
        {
            var resolution = await _virtualFolderService.ResolveAsync(virtualFolder.Definition).ConfigureAwait(false);
            await ExecuteUIThread(() => virtualFolder.ApplyResolution(resolution));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not resolve the folders of virtual folder {VirtualFolderId}.", virtualFolder.VirtualFolderId);
        }
    }

    /// <summary>Header texts and the missing-source bar of the open virtual folder. Runs on the UI thread.</summary>
    private async Task UpdateVirtualFolderPresentationAsync()
    {
        if (ActiveFolder is not VirtualFolderMenuItem virtualFolder)
        {
            VirtualFolderSubtitle = string.Empty;
            VirtualFolderDescription = string.Empty;
            IsVirtualFolderSourceMissing = false;
            VirtualFolderMissingSourceMessage = string.Empty;
            return;
        }

        var accountNames = new Dictionary<Guid, string>();

        try
        {
            foreach (var account in await _accountService.GetAccountsAsync())
            {
                accountNames[account.Id] = account.Name ?? account.Address ?? string.Empty;
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the account names for virtual folder {VirtualFolderId}.", virtualFolder.VirtualFolderId);
        }

        if (!ReferenceEquals(ActiveFolder, virtualFolder))
            return;

        var folderCount = virtualFolder.HandlingFolders.Count();
        var names = virtualFolder.AccountIds
            .Select(accountId => accountNames.GetValueOrDefault(accountId))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();

        var accountsText = VirtualFolderConditions.GetAccountsText(virtualFolder.Definition.Folder.IsAllAccounts, names);
        VirtualFolderSubtitle = folderCount switch
        {
            0 => string.Format(Translator.VirtualFolderList_SubtitleNoFolders, accountsText),
            1 => string.Format(Translator.VirtualFolderList_SubtitleOneFolder, folderCount, accountsText),
            _ => string.Format(Translator.VirtualFolderList_Subtitle, folderCount, accountsText)
        };
        VirtualFolderDescription = VirtualFolderConditions.GetEmptyStateText(virtualFolder.Definition, names);

        var missing = virtualFolder.MissingSources.FirstOrDefault();
        IsVirtualFolderSourceMissing = missing != null;
        VirtualFolderMissingSourceMessage = missing == null
            ? string.Empty
            : string.Format(Translator.VirtualFolderList_MissingSourceMessage, missing.FolderName, missing.AccountName);
    }

    /// <summary>New mail joins an open virtual folder only when it matches the conditions; updates never remove it.</summary>
    private bool MatchesActiveVirtualFolder(MailCopy mail)
        => ActiveFolder is not VirtualFolderMenuItem virtualFolder || VirtualFolderConditions.Matches(virtualFolder.Query, mail, DateTime.Now);

    /// <summary>
    /// Re-resolves the folders, then asks each account to synchronize all of its folders in one request. The list
    /// loads again when every account has reported back.
    /// </summary>
    private async Task SyncVirtualFolderAsync(VirtualFolderMenuItem virtualFolder)
    {
        await ResolveVirtualFolderAsync(virtualFolder).ConfigureAwait(false);

        List<IGrouping<Guid, IMailItemFolder>> accounts = [];

        await ExecuteUIThread(() =>
        {
            if (!ReferenceEquals(ActiveFolder, virtualFolder))
                return;

            accounts = virtualFolder.HandlingFolders.GroupBy(folder => folder.MailAccountId).ToList();
            trackingSynchronizationId = Guid.NewGuid();
            completedTrackingSynchronizationCount = 0;
            expectedTrackingSynchronizationCount = accounts.Count;
        });

        foreach (var account in accounts)
        {
            Messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
            {
                AccountId = account.Key,
                Type = MailSynchronizationType.CustomFolders,
                SynchronizationFolderIds = account.Select(folder => folder.Id).ToList(),
                GroupedSynchronizationTrackingId = trackingSynchronizationId
            }));
        }
    }

    [RelayCommand]
    private void EditVirtualFolder()
    {
        if (ActiveFolder is not VirtualFolderMenuItem virtualFolder)
            return;

        var contextAccountId = virtualFolder.ParentMenuItem is AccountMenuItem accountMenuItem ? accountMenuItem.AccountId : (Guid?)null;
        VirtualFolderNavigation.OpenEditor(NavigationService, virtualFolder.FolderName, virtualFolder.VirtualFolderId, contextAccountId);
    }
}
