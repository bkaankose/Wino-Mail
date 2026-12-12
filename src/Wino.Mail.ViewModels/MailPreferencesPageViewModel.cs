using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Mail behavior that applies to every account: where the app starts, how often mail syncs,
/// how searches begin, and the safety nets around sending and deleting.
/// Presentation of the mail list stays on <see cref="MessageListPageViewModel"/>.
/// </summary>
public partial class MailPreferencesPageViewModel : MailBaseViewModel
{
    private readonly IAccountService _accountService;
    private readonly IKnownImapProviderCatalog _providerCatalog;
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
        IKnownImapProviderCatalog providerCatalog,
        IPlatformCapabilities platformCapabilities,
        IOrganizationPolicyProvider organizationPolicy = null) : base(messenger)
    {
        PreferencesService = preferencesService;

        IsUndoSendManaged = preferencesService.IsUndoSendManaged;
        UndoSendDescription = IsUndoSendManaged && organizationPolicy is not null
            ? string.Format(Translator.Business_ManagedSettingInfo, organizationPolicy.Current.OrganizationName)
            : Translator.SettingsAppPreferences_UndoSendingDrafts_Description;
        _platformCapabilities = platformCapabilities;
        _accountService = accountService;
        _providerCatalog = providerCatalog;

        _emailSyncIntervalMinutes = PreferencesService.EmailSyncIntervalMinutes;
        _undoSendingDraftsIntervalInSeconds = PreferencesService.UndoSendingDraftsIntervalInSeconds;
        _undoDeletingMailsIntervalInSeconds = PreferencesService.UndoDeletingMailsIntervalInSeconds;
        _markAsDelay = PreferencesService.MarkAsDelay;
        _selectedMarkAsOptionIndex = Array.IndexOf(Enum.GetValues<MailMarkAsOption>(), PreferencesService.MarkAsPreference);
    }

    public IPreferencesService PreferencesService { get; }

    /// <summary>
    /// Accounts and linked inboxes the app can open on launch. Only mailboxes with mail access
    /// qualify, because the startup target is a mail folder.
    /// </summary>
    public ObservableCollection<IAccountProviderDetailViewModel> StartupAccounts { get; } = [];

    [ObservableProperty]
    public partial IAccountProviderDetailViewModel StartupAccount { get; set; }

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

    /// <summary>A Wino Business organization keeps undo send on at 10 seconds; both controls are locked.</summary>
    public bool IsUndoSendManaged { get; }

    public bool CanEditUndoSend => !IsUndoSendManaged;

    public bool CanEditUndoSendInterval => CanEditUndoSend && PreferencesService.IsUndoSendingDraftsEnabled;

    public override void OnNavigatedFrom(NavigationMode mode, object parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        PreferencesService.PropertyChanged -= PreferencesChanged;
    }

    private void PreferencesChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(IPreferencesService.IsUndoSendingDraftsEnabled))
            OnPropertyChanged(nameof(CanEditUndoSendInterval));
    }

    public string UndoSendDescription { get; }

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
        PreferencesService.PropertyChanged -= PreferencesChanged;
        PreferencesService.PropertyChanged += PreferencesChanged;

        await LoadStartupAccountsAsync();
    }

    partial void OnStartupAccountChanged(IAccountProviderDetailViewModel value)
    {
        if (!_isLoaded || value == null)
            return;

        PreferencesService.StartupEntityId = value.StartupEntityId;
    }

    private async Task LoadStartupAccountsAsync()
    {
        _isLoaded = false;

        var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false) ?? [];
        var startupCandidates = BuildStartupCandidates(accounts);

        await ExecuteUIThread(() =>
        {
            StartupAccounts.Clear();

            foreach (var candidate in startupCandidates)
            {
                StartupAccounts.Add(candidate);
            }

            StartupAccount = PreferencesService.StartupEntityId is { } startupEntityId
                ? StartupAccounts.FirstOrDefault(account => account.StartupEntityId == startupEntityId)
                : null;

            _isLoaded = true;
        });
    }

    /// <summary>
    /// Groups that combine folders are offered as a single entry and their members are not listed separately,
    /// mirroring how the shell presents them. Members of other groups are offered one by one.
    /// </summary>
    private List<IAccountProviderDetailViewModel> BuildStartupCandidates(IEnumerable<MailAccount> accounts)
    {
        var candidates = new List<IAccountProviderDetailViewModel>();

        var groupedAccounts = accounts
            .OrderBy(account => account.MergedInbox?.CombineFolders == true ? 0 : 1)
            .ThenBy(account => account.Order)
            .ThenBy(account => account.Name)
            .GroupBy(account => account.MergedInbox?.CombineFolders == true ? account.MergedInboxId : null);

        foreach (var accountGroup in groupedAccounts)
        {
            if (accountGroup.Key == null)
            {
                candidates.AddRange(accountGroup
                    .Where(account => account.IsMailAccessGranted)
                    .Select(CreateAccountDetails));

                continue;
            }

            var holdingAccounts = accountGroup.Select(CreateAccountDetails).ToList();

            if (!holdingAccounts.Any(account => account.Account.IsMailAccessGranted))
                continue;

            candidates.Add(new MergedAccountProviderDetailViewModel(accountGroup.First().MergedInbox, holdingAccounts)
            {
                ProviderDetail = holdingAccounts.FirstOrDefault()?.ProviderDetail
            });
        }

        return candidates;
    }

    private AccountProviderDetailViewModel CreateAccountDetails(MailAccount account)
        => new(_providerCatalog.GetProviderDetail(account.ProviderType), account);
}
