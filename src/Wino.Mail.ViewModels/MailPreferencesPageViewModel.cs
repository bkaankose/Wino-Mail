using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Mail behavior that applies to every account: where the app starts, how often mail syncs,
/// how searches begin, and the safety nets around sending and deleting.
/// Presentation of the mail list stays on <see cref="MessageListPageViewModel"/>.
/// </summary>
public partial class MailPreferencesPageViewModel : MailBaseViewModel
{
    private readonly IAccountService _accountService;
    private readonly IVirtualFolderService _virtualFolderService;
    private readonly IPlatformCapabilities _platformCapabilities;

    /// <summary>The mail sync interval is a choice only where the app runs its own timer (not on mobile).</summary>
    public bool IsSyncIntervalAvailable => SettingAvailability.IsAvailable(PlatformSetting.SyncIntervals, _platformCapabilities);

    private bool _isLoaded;
    private int _emailSyncIntervalMinutes;
    private int _undoSendingDraftsIntervalInSeconds;
    private int _undoDeletingMailsIntervalInSeconds;
    private int _markAsDelay;
    private int _selectedMarkAsOptionIndex;

    public MailPreferencesPageViewModel(
        IMessenger messenger,
        IPreferencesService preferencesService,
        IAccountService accountService,
        IVirtualFolderService virtualFolderService,
        IPlatformCapabilities platformCapabilities) : base(messenger)
    {
        PreferencesService = preferencesService;
        _platformCapabilities = platformCapabilities;
        _accountService = accountService;
        _virtualFolderService = virtualFolderService;

        _emailSyncIntervalMinutes = PreferencesService.EmailSyncIntervalMinutes;
        _undoSendingDraftsIntervalInSeconds = PreferencesService.UndoSendingDraftsIntervalInSeconds;
        _undoDeletingMailsIntervalInSeconds = PreferencesService.UndoDeletingMailsIntervalInSeconds;
        _markAsDelay = PreferencesService.MarkAsDelay;
        _selectedMarkAsOptionIndex = Array.IndexOf(Enum.GetValues<MailMarkAsOption>(), PreferencesService.MarkAsPreference);
    }

    public IPreferencesService PreferencesService { get; }

    /// <summary>
    /// Accounts, linked inboxes and virtual folders the app can open on launch. Only mailboxes with mail access
    /// qualify, because the startup target is a mail folder.
    /// </summary>
    public ObservableCollection<MailStartupItemViewModel> StartupItems { get; } = [];

    [ObservableProperty]
    public partial MailStartupItemViewModel StartupItem { get; set; }

    public int EmailSyncIntervalMinutes
    {
        get => _emailSyncIntervalMinutes;
        set
        {
            if (SetProperty(ref _emailSyncIntervalMinutes, value))
            {
                PreferencesService.EmailSyncIntervalMinutes = value;
            }
        }
    }

    public int UndoSendingDraftsIntervalInSeconds
    {
        get => _undoSendingDraftsIntervalInSeconds;
        set
        {
            if (SetProperty(ref _undoSendingDraftsIntervalInSeconds, value))
            {
                PreferencesService.UndoSendingDraftsIntervalInSeconds = value;
            }
        }
    }

    public int UndoDeletingMailsIntervalInSeconds
    {
        get => _undoDeletingMailsIntervalInSeconds;
        set
        {
            if (SetProperty(ref _undoDeletingMailsIntervalInSeconds, value))
            {
                PreferencesService.UndoDeletingMailsIntervalInSeconds = value;
            }
        }
    }

    public int SelectedMarkAsOptionIndex
    {
        get => _selectedMarkAsOptionIndex;
        set
        {
            if (SetProperty(ref _selectedMarkAsOptionIndex, value) && value >= 0)
            {
                PreferencesService.MarkAsPreference = Enum.GetValues<MailMarkAsOption>()[value];
            }
        }
    }

    public int MarkAsDelay
    {
        get => _markAsDelay;
        set
        {
            var normalizedValue = Math.Max(0, value);
            if (SetProperty(ref _markAsDelay, normalizedValue))
            {
                PreferencesService.MarkAsDelay = normalizedValue;
            }
        }
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        await LoadStartupItemsAsync();
    }

    partial void OnStartupItemChanged(MailStartupItemViewModel value)
    {
        if (!_isLoaded || value == null)
            return;

        PreferencesService.StartupEntityId = value.EntityId;
    }

    private async Task LoadStartupItemsAsync()
    {
        _isLoaded = false;

        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false) ?? [];
        var startupCandidates = BuildAccountCandidates(accounts);
        startupCandidates.AddRange(await LoadVirtualFolderCandidatesAsync().ConfigureAwait(false));

        await ExecuteUIThread(() =>
        {
            StartupItems.Clear();

            foreach (var candidate in startupCandidates)
            {
                StartupItems.Add(candidate);
            }

            StartupItem = PreferencesService.StartupEntityId is { } startupEntityId
                ? StartupItems.FirstOrDefault(item => item.EntityId == startupEntityId)
                : null;

            _isLoaded = true;
        });
    }

    /// <summary>
    /// Groups that combine folders are offered as a single entry and their members are not listed separately,
    /// mirroring how the shell presents them. Members of other groups are offered one by one.
    /// </summary>
    private static List<MailStartupItemViewModel> BuildAccountCandidates(IEnumerable<MailAccount> accounts)
    {
        var candidates = new List<MailStartupItemViewModel>();

        var groupedAccounts = accounts
            .OrderBy(account => account.MergedInbox?.CombineFolders == true ? 0 : 1)
            .ThenBy(account => account.Order)
            .ThenBy(account => account.Name)
            .GroupBy(account => account.MergedInbox?.CombineFolders == true ? account.MergedInboxId : null);

        foreach (var accountGroup in groupedAccounts)
        {
            var mailAccounts = accountGroup.Where(account => account.IsMailAccessGranted).ToList();

            if (accountGroup.Key == null)
            {
                candidates.AddRange(mailAccounts.Select(account => new MailStartupItemViewModel(account.Id, account.Name)));
            }
            else if (mailAccounts.FirstOrDefault()?.MergedInbox is { } mergedInbox)
            {
                candidates.Add(new MailStartupItemViewModel(mergedInbox.Id, mergedInbox.Name));
            }
        }

        return candidates;
    }

    private async Task<List<MailStartupItemViewModel>> LoadVirtualFolderCandidatesAsync()
    {
        try
        {
            var definitions = await _virtualFolderService.GetAllAsync().ConfigureAwait(false);
            var resolutions = await _virtualFolderService.ResolveAllAsync(definitions).ConfigureAwait(false);

            return definitions
                .Where(definition => resolutions.TryGetValue(definition.Folder.Id, out var resolution) && resolution.AccountIds.Count > 0)
                .Select(definition => new MailStartupItemViewModel(
                    definition.Folder.Id,
                    string.Format(Translator.SettingsStartupItem_VirtualFolder, definition.Folder.Name)))
                .ToList();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not load the virtual folders for the startup item setting.");
            return [];
        }
    }
}
