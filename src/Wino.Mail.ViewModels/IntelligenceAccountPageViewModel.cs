#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// One mail account set up for Wino Intelligence: its status, the folders it reads, the labels shown in the mail
/// list and the data on this device.
/// </summary>
public partial class IntelligenceAccountPageViewModel : MailBaseViewModel,
    IRecipient<MailIntelligenceJobChanged>,
    IRecipient<WinoIntelligenceAccessChanged>
{
    private readonly IMailDialogService _dialogService;
    private readonly IAccountService _accountService;
    private readonly IIntelligenceSetupService _setupService;
    private readonly IWinoLogger? _logger;
    private readonly SemaphoreSlim _indicatorUpdateGate = new(1, 1);

    public IntelligenceAccountPageViewModel(
        IMessenger messenger,
        IMailDialogService dialogService,
        IAccountService accountService,
        IIntelligenceSetupService setupService,
        IWinoLogger? logger = null) : base(messenger)
    {
        _dialogService = dialogService;
        _accountService = accountService;
        _setupService = setupService;
        _logger = logger;
    }

    public ObservableCollection<IntelligenceIndicatorSettingsItem> IntelligenceIndicatorSettings { get; } = [];

    [ObservableProperty]
    public partial MailAccount? Account { get; set; }

    [ObservableProperty]
    public partial string AccountAddress { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeFoldersCommand), nameof(DeleteDataCommand), nameof(DisconnectCommand))]
    public partial bool IsPageReady { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeFoldersCommand), nameof(DeleteDataCommand), nameof(DisconnectCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyCanExecuteChangedFor(nameof(ChangeFoldersCommand), nameof(DisconnectCommand))]
    public partial bool IsSetUp { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsReadingMail { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial int ReadCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial int ReadTotal { get; set; }

    public string StatusText => !IsSetUp
        ? Translator.IntelligenceSetup_StatusNotSetUp
        : IsReadingMail
            ? ReadTotal > 0
                ? string.Format(Translator.IntelligenceSetup_StatusReadingProgress, ReadCount, ReadTotal)
                : Translator.IntelligenceSetup_StatusReading
            : Translator.IntelligenceSetup_StatusOn;

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        if (parameters is not Guid accountId)
            return;

        IsPageReady = false;
        try
        {
            var account = await _accountService.GetAccountAsync(accountId).ConfigureAwait(false)
                ?? throw new InvalidOperationException(Translator.Exception_NullAssignedAccount);
            var state = await _setupService.GetSetupStateAsync(accountId).ConfigureAwait(false);

            await ExecuteUIThread(() =>
            {
                Account = account;
                AccountAddress = account.Address;
                ReplaceIndicatorSettings(account.Preferences?.ExcludedIntelligenceIndicatorIds);
                ApplyState(state);
                IsPageReady = true;
            });
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(OnNavigatedTo));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, exception.Message, InfoBarMessageType.Error);
        }
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<MailIntelligenceJobChanged>(this);
        Messenger.Register<WinoIntelligenceAccessChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        Messenger.Unregister<MailIntelligenceJobChanged>(this);
        Messenger.Unregister<WinoIntelligenceAccessChanged>(this);
        base.UnregisterRecipients();
    }

    public void Receive(MailIntelligenceJobChanged message)
    {
        if (Account?.Id != message.AccountId)
            return;

        _ = ExecuteUIThread(() => ApplyReading(
            message.Snapshot.IsActive,
            message.Snapshot.ProcessedMessageCount,
            message.Snapshot.SelectedMessageCount));
    }

    public void Receive(WinoIntelligenceAccessChanged message)
    {
        if (Account is { } account)
            _ = RefreshStateAsync(account.Id);
    }

    private bool CanChangeFolders() => IsPageReady && IsSetUp && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanChangeFolders))]
    private async Task ChangeFoldersAsync()
    {
        if (Account is not { } account)
            return;

        try
        {
            await ExecuteUIThread(() => IsBusy = true);
            var folders = await _setupService.GetFolderChoicesAsync(account.Id);
            var result = await _dialogService.ShowIntelligenceSetupDialogAsync(
                new IntelligenceSetupDialogRequest(account.Id, account.Address, folders, IsFoldersOnly: true)).ConfigureAwait(false);
            if (result is null)
                return;

            await _setupService.ChangeFoldersAsync(account.Id, result.Folders).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(ChangeFoldersAsync));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.IntelligenceSetup_SaveFailed, InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    private bool CanDeleteData() => IsPageReady && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanDeleteData))]
    private async Task DeleteDataAsync()
    {
        if (Account is not { } account ||
            !await _dialogService.ShowConfirmationDialogAsync(
                string.Format(Translator.IntelligenceSetup_DeleteDataMessage, account.Address),
                Translator.IntelligenceSetup_DeleteDataTitle,
                Translator.Buttons_Delete).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            await ExecuteUIThread(() => IsBusy = true);
            await _setupService.DeleteDataAsync(account.Id).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(DeleteDataAsync));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, exception.Message, InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    private bool CanDisconnect() => IsPageReady && IsSetUp && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAsync()
    {
        if (Account is not { } account)
            return;

        var choice = await _dialogService.ShowIntelligenceDisconnectDialogAsync(account.Address).ConfigureAwait(false);
        if (!choice.IsConfirmed)
            return;

        try
        {
            await ExecuteUIThread(() => IsBusy = true);
            await _setupService.DisconnectAsync(account.Id, choice.DeleteData).ConfigureAwait(false);
            await RefreshStateAsync(account.Id).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(DisconnectAsync));
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, exception.Message, InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    public async Task<bool> SetIntelligenceIndicatorVisibilityAsync(string indicatorId, bool isVisible)
    {
        if (!IsPageReady || Account is not { } account || string.IsNullOrWhiteSpace(indicatorId))
            return isVisible;

        await _indicatorUpdateGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!ReferenceEquals(Account, account))
                return isVisible;

            var previousExcluded = account.Preferences.ExcludedIntelligenceIndicatorIds.ToHashSet(StringComparer.Ordinal);
            var previousVisible = !previousExcluded.Contains(indicatorId);
            if (previousVisible == isVisible)
                return previousVisible;

            var updatedExcluded = previousExcluded.ToHashSet(StringComparer.Ordinal);
            if (isVisible)
                updatedExcluded.Remove(indicatorId);
            else
                updatedExcluded.Add(indicatorId);

            try
            {
                account.Preferences.ExcludedIntelligenceIndicatorIds = updatedExcluded;
                await _accountService.UpdateAccountPreferencesAsync(account.Preferences).ConfigureAwait(false);
                await ExecuteUIThread(() => SetIndicatorVisible(account, indicatorId, isVisible));
                return isVisible;
            }
            catch (Exception exception)
            {
                account.Preferences.ExcludedIntelligenceIndicatorIds = previousExcluded;
                await ExecuteUIThread(() => SetIndicatorVisible(account, indicatorId, previousVisible));
                _logger?.CaptureException(exception, nameof(SetIntelligenceIndicatorVisibilityAsync));
                _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, exception.Message, InfoBarMessageType.Error);
                return previousVisible;
            }
        }
        finally
        {
            _indicatorUpdateGate.Release();
        }
    }

    private async Task RefreshStateAsync(Guid accountId)
    {
        try
        {
            var state = await _setupService.GetSetupStateAsync(accountId).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                if (Account?.Id == accountId)
                    ApplyState(state);
            });
        }
        catch (Exception exception)
        {
            _logger?.CaptureException(exception, nameof(RefreshStateAsync));
        }
    }

    private void ApplyState(IntelligenceSetupState state)
    {
        IsSetUp = state.IsSetUp;
        ApplyReading(state.IsReadingMail, state.ReadMessageCount, state.TotalMessageCount);
    }

    private void ApplyReading(bool isReadingMail, int readCount, int readTotal)
    {
        IsReadingMail = IsSetUp && isReadingMail;
        ReadCount = readCount;
        ReadTotal = readTotal;
    }

    private void SetIndicatorVisible(MailAccount account, string indicatorId, bool isVisible)
    {
        if (!ReferenceEquals(Account, account))
            return;

        var item = IntelligenceIndicatorSettings.FirstOrDefault(x => x.Identifier == indicatorId);
        if (item is not null)
            item.IsVisible = isVisible;
    }

    private void ReplaceIndicatorSettings(IEnumerable<string>? excludedIndicatorIds)
    {
        IntelligenceIndicatorSettings.Clear();
        foreach (var item in IntelligenceIndicatorSettingsCatalog.Create(excludedIndicatorIds?.ToHashSet(StringComparer.Ordinal)))
            IntelligenceIndicatorSettings.Add(item);
    }
}
