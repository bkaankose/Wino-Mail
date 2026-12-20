using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.MimeBackfill;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Extensions;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>The overall state the Storage page's top card shows, in priority order from the most urgent.</summary>
public enum StorageHealthState
{
    UpToDate,
    Paused,
    Working,
    Rebuilding,
    NeedsAttention
}

/// <summary>
/// Storage: the state of the background download and the search index (desktop heads, where
/// <see cref="IPlatformCapabilities.LocalSearch"/> is on), and the user's own deletion of downloaded mail.
/// The state lives in the services, so the page shows the live state whenever it is opened and polls it while open.
/// </summary>
public partial class StoragePageViewModel(IMessenger messenger,
    IAccountService accountService,
    IMimeFileService mimeFileService,
    IMailService mailService,
    IMailDialogService dialogService,
    IMimeBackfillService mimeBackfillService,
    IPlatformCapabilities platformCapabilities,
    IAdvancedSearchService? advancedSearch = null,
    IMailShellClient? mailShell = null) : MailBaseViewModel(messenger),
    IRecipient<MimeBackfillStatusChanged>, IRecipient<AccountUpdatedMessage>
{
    private static readonly TimeSpan HealthPollInterval = TimeSpan.FromSeconds(2);

    private readonly ILogger _logger = Log.ForContext<StoragePageViewModel>();
    private readonly IAccountService _accountService = accountService;
    private readonly IMimeFileService _mimeFileService = mimeFileService;
    private readonly IMailService _mailService = mailService;
    private readonly IMailDialogService _dialogService = dialogService;
    private readonly IMimeBackfillService _mimeBackfillService = mimeBackfillService;
    private readonly IAdvancedSearchService? _advancedSearch = platformCapabilities.LocalSearch ? advancedSearch : null;
    private readonly IMailShellClient? _mailShell = mailShell;
    private readonly SemaphoreSlim _healthGate = new(1, 1);
    private CancellationTokenSource? _healthPolling;

    public ObservableCollection<AccountStorageItemViewModel> AccountStorageItems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    public partial bool IsCleaning { get; set; }

    [ObservableProperty]
    public partial string MimeRootPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = "";

    public bool IsBusy => IsLoading || IsCleaning;

    /// <summary>The download and search state is shown only where mail is downloaded and indexed in the background.</summary>
    public bool IsSyncHealthAvailable { get; } = platformCapabilities.LocalSearch;

    public bool IsSearchIndexAvailable => _advancedSearch != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HealthTitle), nameof(HealthDescription))]
    public partial StorageHealthState HealthState { get; set; } = StorageHealthState.UpToDate;

    public string HealthTitle => HealthState switch
    {
        StorageHealthState.NeedsAttention => Translator.SettingsStorage_Health_AttentionTitle,
        StorageHealthState.Rebuilding => Translator.SettingsStorage_Health_RebuildingTitle,
        StorageHealthState.Working => Translator.SettingsStorage_Health_WorkingTitle,
        StorageHealthState.Paused => Translator.SettingsStorage_Health_PausedTitle,
        _ => Translator.SettingsStorage_Health_UpToDateTitle
    };

    public string HealthDescription => HealthState switch
    {
        StorageHealthState.NeedsAttention => Translator.SettingsStorage_Health_AttentionDescription,
        StorageHealthState.Rebuilding => Translator.SettingsStorage_Health_RebuildingDescription,
        StorageHealthState.Working => Translator.SettingsStorage_Health_WorkingDescription,
        StorageHealthState.Paused => Translator.SettingsStorage_Health_PausedDescription,
        _ => Translator.SettingsStorage_Health_UpToDateDescription
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndexPillText), nameof(IndexTone), nameof(IsIndexProgressVisible), nameof(CanRebuildIndex))]
    [NotifyCanExecuteChangedFor(nameof(RebuildIndexCommand))]
    public partial SearchIndexState IndexState { get; set; } = SearchIndexState.Idle;

    public string IndexPillText => IndexState switch
    {
        SearchIndexState.Rebuilding => Translator.SettingsStorage_Pill_Rebuilding,
        SearchIndexState.Indexing => Translator.SettingsStorage_Pill_Indexing,
        _ => Translator.SettingsStorage_Pill_UpToDate
    };

    public StorageStatusTone IndexTone => IndexState == SearchIndexState.Idle ? StorageStatusTone.Success : StorageStatusTone.Accent;

    public bool IsIndexProgressVisible => IndexState != SearchIndexState.Idle;

    public bool CanRebuildIndex => _advancedSearch != null && IndexState != SearchIndexState.Rebuilding;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        await ExecuteUIThread(() => SummaryText = Translator.SettingsStorage_NoLocalMimeDataFound);

        await RefreshStorageAsync();
        StartHealthPolling();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        StopHealthPolling();
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<MimeBackfillStatusChanged>(this);
        Messenger.Register<AccountUpdatedMessage>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<MimeBackfillStatusChanged>(this);
        Messenger.Unregister<AccountUpdatedMessage>(this);
    }

    void IRecipient<MimeBackfillStatusChanged>.Receive(MimeBackfillStatusChanged message) => _ = RefreshHealthAsync(CancellationToken.None);

    void IRecipient<AccountUpdatedMessage>.Receive(AccountUpdatedMessage message) => _ = RefreshHealthAsync(CancellationToken.None);

    private void StartHealthPolling()
    {
        if (!IsSyncHealthAvailable)
            return;

        StopHealthPolling();
        var polling = new CancellationTokenSource();
        _healthPolling = polling;
        _ = PollHealthAsync(polling.Token);
    }

    private void StopHealthPolling()
    {
        var polling = Interlocked.Exchange(ref _healthPolling, null);
        polling?.Cancel();
        polling?.Dispose();
    }

    private async Task PollHealthAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(HealthPollInterval);

            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                await RefreshHealthAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RefreshHealthAsync(CancellationToken cancellationToken)
    {
        if (!IsSyncHealthAvailable)
            return;

        // A refresh that is already running reads the same state; the next tick or message reads it again.
        if (!await _healthGate.WaitAsync(0, CancellationToken.None).ConfigureAwait(false))
            return;

        try
        {
            var statuses = await _mimeBackfillService.GetAccountStatusesAsync(cancellationToken).ConfigureAwait(false);
            var indexState = _advancedSearch?.IndexState ?? SearchIndexState.Idle;
            var statusMap = statuses.ToDictionary(status => status.AccountId);

            await ExecuteUIThread(() =>
            {
                foreach (var item in AccountStorageItems)
                    item.DownloadStatus = statusMap.GetValueOrDefault(item.Account.Id);

                IndexState = indexState;
                HealthState = GetHealthState(AccountStorageItems, indexState);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to read the download and search state.");
        }
        finally
        {
            _healthGate.Release();
        }
    }

    private static StorageHealthState GetHealthState(IEnumerable<AccountStorageItemViewModel> items, SearchIndexState indexState)
    {
        var accounts = items.Where(item => item.HasStatus).ToList();

        if (accounts.Any(item => item.NeedsAction))
            return StorageHealthState.NeedsAttention;

        if (indexState == SearchIndexState.Rebuilding)
            return StorageHealthState.Rebuilding;

        if (indexState == SearchIndexState.Indexing
            || accounts.Any(item => item.State is AccountDownloadState.Downloading or AccountDownloadState.WaitingForSynchronization))
            return StorageHealthState.Working;

        if (accounts.Any(item => item.State == AccountDownloadState.Paused))
            return StorageHealthState.Paused;

        return StorageHealthState.UpToDate;
    }

    [RelayCommand(CanExecute = nameof(CanRebuildIndex))]
    private async Task RebuildIndexAsync()
    {
        if (_advancedSearch == null || !CanRebuildIndex)
            return;

        bool approved = await _dialogService.ShowConfirmationDialogAsync(
            Translator.SettingsStorage_Rebuild_Confirm_Message,
            Translator.SettingsStorage_Rebuild_Confirm_Title,
            Translator.SettingsStorage_Rebuild_Confirm_Button);

        if (!approved)
            return;

        _advancedSearch.RequestIndexRebuild();

        // Shown at once: a poll that is already running would skip the refresh below.
        await ExecuteUIThread(() =>
        {
            IndexState = SearchIndexState.Rebuilding;
            HealthState = GetHealthState(AccountStorageItems, IndexState);
        });
        await RefreshHealthAsync(CancellationToken.None);
    }

    [RelayCommand]
    private async Task SignInAsync(AccountStorageItemViewModel accountItem)
    {
        if (accountItem == null || _mailShell == null)
            return;

        try
        {
            var account = await _accountService.GetAccountAsync(accountItem.Account.Id).ConfigureAwait(false);

            if (account == null)
                return;

            await ExecuteUIThreadAsync(() => _mailShell.HandleAccountAttentionAsync(account)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to fix account {AccountId} from the Storage page.", accountItem.Account.Id);
        }

        await RefreshHealthAsync(CancellationToken.None);
    }

    partial void OnIsLoadingChanged(bool value)
    {
        UpdateAccountBusyState();
    }

    partial void OnIsCleaningChanged(bool value)
    {
        UpdateAccountBusyState();
    }

    private void UpdateAccountBusyState()
    {
        Dispatcher.ExecuteOnUIThread(() =>
        {
            foreach (var item in AccountStorageItems)
            {
                item.IsBusy = IsBusy;
            }
        });
    }

    [RelayCommand]
    private async Task RefreshStorageAsync()
    {
        if (IsBusy) return;

        await ExecuteUIThread(() => { IsLoading = true; });

        try
        {
            var mimeRootPath = _mimeFileService.GetMimeRootPath();
            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            // The desktop page shows states instead of sizes, so it skips the walk over the MIME folder.
            var sizeMap = IsSyncHealthAvailable
                ? new Dictionary<Guid, long>()
                : await _mimeFileService.GetAccountsMimeStorageSizesAsync(accounts.Select(a => a.Id)).ConfigureAwait(false);

            var storageItems = accounts
                .Select(account =>
                {
                    sizeMap.TryGetValue(account.Id, out var accountSize);
                    var viewModel = new AccountStorageItemViewModel(account, accountSize, DeleteAllCommand, DeleteOlderThanOneMonthCommand, DeleteOlderThanThreeMonthsCommand, DeleteOlderThanSixMonthsCommand, DeleteOlderThanOneYearCommand,
                        _mailShell != null ? SignInCommand : null);
                    viewModel.SizeDescription = string.Format(Translator.SettingsStorage_AccountUsageDescription, viewModel.SizeText);
                    return viewModel;
                })
                .OrderByDescending(a => a.SizeBytes)
                .ThenBy(a => a.Account.Order)
                .ToList();

            await ExecuteUIThread(() =>
            {
                MimeRootPath = mimeRootPath;
                AccountStorageItems.Clear();

                foreach (var item in storageItems)
                {
                    AccountStorageItems.Add(item);
                }

                var total = storageItems.Sum(a => a.SizeBytes);
                SummaryText = storageItems.Count == 0
                    ? Translator.SettingsStorage_NoAccountsFound
                    : string.Format(Translator.SettingsStorage_TotalUsage, total.GetBytesReadable());
            });

            await RefreshHealthAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to refresh storage data.");
            await ExecuteUIThread(() =>
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, Core.Domain.Enums.InfoBarMessageType.Error);
            });
        }
        finally
        {
            await ExecuteUIThread(() => { IsLoading = false; });
        }
    }

    [RelayCommand]
    private async Task DeleteAllAsync(AccountStorageItemViewModel accountItem)
    {
        if (accountItem == null || IsBusy) return;

        bool approved = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.SettingsStorage_DeleteAll_Confirm_Message, accountItem.AccountName),
            Translator.SettingsStorage_DeleteAll_Confirm_Title,
            Translator.Buttons_Delete);

        if (!approved) return;

        await ExecuteUIThread(() => { IsCleaning = true; });

        try
        {
            await _mimeFileService.DeleteUserMimeCacheAsync(accountItem.Account.Id, keepSearchEntries: true).ConfigureAwait(false);
            await _mimeBackfillService.NoteUserDeletionAsync(accountItem.Account.Id, DateTime.UtcNow).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SettingsStorage_DeleteAll_Success, Core.Domain.Enums.InfoBarMessageType.Success);
            });
            await RefreshStorageAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to delete all MIME content for account {AccountId}", accountItem.Account.Id);
            await ExecuteUIThread(() =>
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, Core.Domain.Enums.InfoBarMessageType.Error);
            });
        }
        finally
        {
            await ExecuteUIThread(() => { IsCleaning = false; });
        }
    }

    [RelayCommand]
    private Task DeleteOlderThanOneMonthAsync(AccountStorageItemViewModel accountItem)
        => DeleteOlderThanAsync(accountItem, 1);

    [RelayCommand]
    private Task DeleteOlderThanThreeMonthsAsync(AccountStorageItemViewModel accountItem)
        => DeleteOlderThanAsync(accountItem, 3);

    [RelayCommand]
    private Task DeleteOlderThanSixMonthsAsync(AccountStorageItemViewModel accountItem)
        => DeleteOlderThanAsync(accountItem, 6);

    [RelayCommand]
    private Task DeleteOlderThanOneYearAsync(AccountStorageItemViewModel accountItem)
        => DeleteOlderThanAsync(accountItem, 12);

    private async Task DeleteOlderThanAsync(AccountStorageItemViewModel accountItem, int months)
    {
        if (accountItem == null || IsBusy) return;

        string rangeText = GetRangeText(months);

        bool approved = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.SettingsStorage_DeleteOld_Confirm_Message, rangeText, accountItem.AccountName),
            Translator.SettingsStorage_DeleteOld_Confirm_Title,
            Translator.Buttons_Delete);

        if (!approved) return;

        await ExecuteUIThread(() => { IsCleaning = true; });

        try
        {
            var cutoffDateUtc = DateTime.UtcNow.AddMonths(-months);
            var mailCopies = await _mailService
                .GetMailCopiesBeforeDateAsync(accountItem.Account.Id, cutoffDateUtc)
                .ConfigureAwait(false);
            var deletedDirectoryCount = mailCopies.Count == 0
                ? 0
                : await _mimeFileService
                    .DeleteMimeStorageAsync(accountItem.Account.Id, mailCopies.Select(copy => copy.FileId))
                    .ConfigureAwait(false);

            await _mimeBackfillService.NoteUserDeletionAsync(accountItem.Account.Id, cutoffDateUtc).ConfigureAwait(false);

            await ExecuteUIThread(() =>
            {
                _dialogService.InfoBarMessage(
                    Translator.GeneralTitle_Info,
                    string.Format(Translator.SettingsStorage_DeleteOld_Success, deletedDirectoryCount, rangeText),
                    Core.Domain.Enums.InfoBarMessageType.Success);
            });

            await RefreshStorageAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to delete MIME content by cutoff for account {AccountId}", accountItem.Account.Id);
            await ExecuteUIThread(() =>
            {
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, Core.Domain.Enums.InfoBarMessageType.Error);
            });
        }
        finally
        {
            await ExecuteUIThread(() => { IsCleaning = false; });
        }
    }

    private static string GetRangeText(int months)
    {
        return months switch
        {
            1 => Translator.SettingsStorage_1Month,
            3 => Translator.SettingsStorage_3Months,
            6 => Translator.SettingsStorage_6Months,
            12 => Translator.SettingsStorage_1Year,
            _ => string.Format(Translator.SettingsStorage_Months, months)
        };
    }
}
