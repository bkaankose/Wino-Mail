using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.MailFileImport;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Settings;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Requests;
using Serilog;

namespace Wino.Mail.ViewModels;

/// <summary>
/// The single home for backups: a file on this PC, and the encrypted copy in the Wino Account.
/// This is app-wide data, so it lives under General rather than with a single account.
/// </summary>
public partial class BackupRestorePageViewModel : CoreBaseViewModel,
    IRecipient<WinoAccountProfileUpdatedMessage>,
    IRecipient<WinoAccountProfileDeletedMessage>,
    IRecipient<MailFileImportProgressChanged>
{

    private readonly IMailDialogService _dialogService;
    private readonly IWinoAccountDataSyncService _syncService;
    private readonly AppearanceSnapshotService _appearance;
    private readonly IWinoAccountProfileService _profileService;
    private readonly IAppLockService _appLockService;
    private readonly IMailFileImportService _mailFileImportService;
    private readonly WinoRequestCoordinator _requestCoordinator;

    public BackupRestorePageViewModel(IMessenger messenger, IMailDialogService dialogService,
                                      IWinoAccountDataSyncService syncService,
                                      AppearanceSnapshotService appearance,
                                      IWinoAccountProfileService profileService,
                                      IAppLockService appLockService,
                                      IMailFileImportService mailFileImportService,
                                      WinoRequestCoordinator requestCoordinator) : base(messenger)
    {
        _dialogService = dialogService;
        _syncService = syncService;
        _appearance = appearance;
        _profileService = profileService;
        _appLockService = appLockService;
        _mailFileImportService = mailFileImportService;
        _requestCoordinator = requestCoordinator;
    }

    /// <summary>
    /// One flag for both backups: a file transfer and a Wino Account transfer never run together.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportLocalDataCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportLocalDataCommand))]
    [NotifyCanExecuteChangedFor(nameof(ExportToWinoAccountCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFromWinoAccountCommand))]
    public partial bool IsDataTransferInProgress { get; set; }

    /// <summary>
    /// Enables the Wino Account options. False keeps both cards disabled until the profile is read.
    /// </summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportToWinoAccountCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportFromWinoAccountCommand))]
    public partial bool IsWinoAccountSignedIn { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportMailFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelMailFileImportCommand))]
    public partial bool IsMailFileImportRunning { get; set; }

    /// <summary>False while the folders are created, when the amount of work is not known.</summary>
    [ObservableProperty]
    public partial bool IsMailFileImportProgressKnown { get; set; }

    [ObservableProperty]
    public partial double MailFileImportPercentage { get; set; }

    /// <summary>The running import or the result of the last one; empty when there was none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMailFileImportStatus))]
    public partial string MailFileImportStatus { get; set; } = string.Empty;

    public bool HasMailFileImportStatus => MailFileImportStatus.Length > 0;

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        _ = LoadWinoAccountStateAsync();
        ShowMailFileImportProgress();
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<WinoAccountProfileUpdatedMessage>(this);
        Messenger.Register<WinoAccountProfileDeletedMessage>(this);
        Messenger.Register<MailFileImportProgressChanged>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<WinoAccountProfileUpdatedMessage>(this);
        Messenger.Unregister<WinoAccountProfileDeletedMessage>(this);
        Messenger.Unregister<MailFileImportProgressChanged>(this);
    }

    public void Receive(WinoAccountProfileUpdatedMessage message)
        => _ = LoadWinoAccountStateAsync();

    public void Receive(WinoAccountProfileDeletedMessage message)
        => _ = LoadWinoAccountStateAsync();

    public void Receive(MailFileImportProgressChanged message)
        => _ = ExecuteUIThread(ShowMailFileImportProgress);

    private void ShowMailFileImportProgress()
    {
        if (_mailFileImportService.Progress is not { } progress)
            return;

        IsMailFileImportRunning = progress.IsRunning;
        IsMailFileImportProgressKnown = progress.State != MailFileImportState.PreparingFolders;
        MailFileImportPercentage = progress.TotalCount == 0 ? 0 : 100d * progress.ProcessedCount / progress.TotalCount;
        MailFileImportStatus = MailFileImportText.Describe(progress);
    }

    [RelayCommand(CanExecute = nameof(CanImportMailFile))]
    private async Task ImportMailFileAsync()
    {
        try
        {
            var files = await _dialogService.PickFilesMetadataAsync(".pst", ".ost");
            if (files.Count == 0) return;

            var request = await _dialogService.ShowMailFileImportDialogAsync(files[0].FullFilePath);
            if (request is null) return;

            try
            {
                await _mailFileImportService.StartAsync(request);
            }
            catch (MailOperationDecisionRequiredException ex) when (ex.Decision == MailOperationDecision.AuthorizeMailImport)
            {
                if (await _requestCoordinator.AuthorizeMailImportAsync(request.AccountId, Translator.MailFileImport_AuthorizeTitle, Translator.MailFileImport_AuthorizeMessage))
                    await _mailFileImportService.StartAsync(request);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Starting the mail file import failed.");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    private bool CanImportMailFile() => !IsMailFileImportRunning;

    [RelayCommand(CanExecute = nameof(IsMailFileImportRunning))]
    private void CancelMailFileImport() => _mailFileImportService.Cancel();

    private async Task LoadWinoAccountStateAsync()
    {
        var isSignedIn = false;

        try
        {
            isSignedIn = await _profileService.HasSignedInAccountAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Treat an unreadable profile as signed out. The Wino Account options stay disabled.
        }

        await ExecuteUIThread(() => IsWinoAccountSignedIn = isSignedIn);
    }

    [RelayCommand]
    private void OpenWinoAccountManagement()
        => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.WinoAccountManagementPage));

    [RelayCommand(CanExecute = nameof(CanTransferWinoAccountData))]
    private async Task ExportToWinoAccountAsync()
    {
        if (!await ExecuteUIThreadAsync(_appLockService.RequestVerificationAsync).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var isConfirmed = await ExecuteUIThreadAsync(_dialogService.ShowWinoAccountExportDialogAsync).ConfigureAwait(false);
            if (!isConfirmed)
            {
                return;
            }

            await ExecuteUIThread(() => IsDataTransferInProgress = true);

            var result = await _syncService.ExportAsync(new WinoAccountSyncSelection() { Appearance = _appearance.Capture() }, PromptSyncSecretAsync).ConfigureAwait(false);

            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Info,
                BuildExportSuccessMessage(result),
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                WinoAccountApiErrorTranslator.Describe(ex),
                InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsDataTransferInProgress = false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanTransferWinoAccountData))]
    private async Task ImportFromWinoAccountAsync()
    {
        await ExecuteUIThread(() => IsDataTransferInProgress = true);

        try
        {
            var result = await _syncService.ImportAsync(new WinoAccountSyncSelection(), PromptSyncSecretAsync).ConfigureAwait(false);

            if (result.Appearance != null)
            {
                await ExecuteUIThread(() => _appearance.Apply(result.Appearance));
            }

            if (!result.HasAnyRemoteData)
            {
                _dialogService.InfoBarMessage(
                    Translator.GeneralTitle_Info,
                    Translator.WinoAccount_Management_NoRemoteSettings,
                    InfoBarMessageType.Information);
                return;
            }

            var messageType = result.FailedPreferenceCount > 0
                ? InfoBarMessageType.Warning
                : InfoBarMessageType.Success;

            _dialogService.InfoBarMessage(
                result.FailedPreferenceCount > 0 ? Translator.GeneralTitle_Warning : Translator.GeneralTitle_Info,
                BuildImportMessage(result),
                messageType);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                WinoAccountApiErrorTranslator.Describe(ex),
                InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsDataTransferInProgress = false);
        }
    }

    private bool CanTransferWinoAccountData() => IsWinoAccountSignedIn && !IsDataTransferInProgress;

    [RelayCommand(CanExecute = nameof(CanTransferLocalData))]
    private async Task ExportLocalDataAsync()
    {
        if (!await ExecuteUIThreadAsync(_appLockService.RequestVerificationAsync).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            // Write to exactly the path the platform returns. On macOS this is the URL of the save
            // panel, the only location the sandbox grants; on Windows it is the picked folder plus this name.
            var suggestedFileName = WinoAccountSyncFileExportResult.CreateFileName(DateTime.Now);
            var exportPath = await ExecuteUIThreadAsync(
                () => _dialogService.PickFilePathAsync(suggestedFileName))
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(exportPath))
            {
                return;
            }

            await ExecuteUIThread(() => IsDataTransferInProgress = true);

            var exportResult = await _syncService.ExportToFileAsync(new() { Appearance = _appearance.Capture() }, PromptSyncSecretAsync).ConfigureAwait(false);
            await File.WriteAllBytesAsync(exportPath, exportResult.Content).ConfigureAwait(false);

            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Info,
                $"{BuildExportSuccessMessage(exportResult.ExportResult)} {string.Format(Translator.WinoAccount_Management_LocalDataSaved, exportPath)}",
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, WinoAccountApiErrorTranslator.Describe(ex), InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsDataTransferInProgress = false);
        }
    }

    [RelayCommand(CanExecute = nameof(CanTransferLocalData))]
    private async Task ImportLocalDataAsync()
    {
        try
        {
            var fileContent = await ExecuteUIThreadAsync(
                () => _dialogService.PickWindowsFileContentAsync(".winosnap"))
                .ConfigureAwait(false);

            if (fileContent.Length == 0)
            {
                return;
            }

            await ExecuteUIThread(() => IsDataTransferInProgress = true);

            await ExecuteUIThreadAsync(async () =>
            {
                var result = await _syncService.ImportFromFileAsync(fileContent, PromptSyncSecretAsync).ConfigureAwait(false);
                if (result.Appearance != null)
                {
                    await ExecuteUIThread(() => _appearance.Apply(result.Appearance));
                }

                var messageType = result.FailedPreferenceCount > 0
               ? InfoBarMessageType.Warning
               : InfoBarMessageType.Success;

                _dialogService.InfoBarMessage(
                    result.FailedPreferenceCount > 0 ? Translator.GeneralTitle_Warning : Translator.GeneralTitle_Info,
                    BuildImportMessage(result),
                    messageType);
            });
        }
        catch (JsonException)
        {
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                Translator.WinoAccount_Management_LocalDataInvalidFile,
                InfoBarMessageType.Error);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, WinoAccountApiErrorTranslator.Describe(ex), InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsDataTransferInProgress = false);
        }
    }

    private bool CanTransferLocalData() => !IsDataTransferInProgress;

    private Task<string?> PromptSyncSecretAsync(SyncSnapshotSecretRequest request)
        => ExecuteUIThreadAsync(() => _dialogService.ShowWinoAccountSyncSecretDialogAsync(request));

    private static string BuildExportSuccessMessage(WinoAccountSyncExportResult result)
    {
        var parts = new Collection<string>();

        if (result.IncludedPreferences)
        {
            parts.Add(Translator.WinoAccount_Management_ExportPreferencesSucceeded);
        }

        if (result.IncludedAccounts)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ExportAccountsSucceeded, result.ExportedMailboxCount));
        }

        if (result.ExportedAccountDataCount > 0)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ExportAccountDataSucceeded, result.ExportedAccountDataCount));
        }

        if (result.ExportedAppDataCount > 0)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ExportAppDataSucceeded, result.ExportedAppDataCount));
        }

        if (parts.Count == 0)
        {
            parts.Add(Translator.WinoAccount_Management_ExportSucceeded);
        }

        return string.Join(" ", parts);
    }

    private static string BuildImportMessage(WinoAccountSyncImportResult result)
    {
        var parts = new Collection<string>();

        if (result.HadRemotePreferences)
        {
            parts.Add(result.FailedPreferenceCount > 0
                ? string.Format(Translator.WinoAccount_Management_ImportPartial, result.AppliedPreferenceCount, result.FailedPreferenceCount)
                : string.Format(Translator.WinoAccount_Management_ImportPreferencesSucceeded, result.AppliedPreferenceCount));
        }

        if (result.ImportedMailboxCount > 0)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ImportAccountsSucceeded, result.ImportedMailboxCount));
        }

        if (result.SkippedDuplicateMailboxCount > 0)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ImportDuplicateAccountsSkipped_Device, result.SkippedDuplicateMailboxCount));
        }

        if (result.AppliedAccountDataCount > 0)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ImportAccountDataSucceeded, result.AppliedAccountDataCount));
        }

        if (result.AppliedAppDataCount > 0)
        {
            parts.Add(string.Format(Translator.WinoAccount_Management_ImportAppDataSucceeded, result.AppliedAppDataCount));
        }

        if (parts.Count == 0)
        {
            parts.Add(Translator.WinoAccount_Management_ImportEmpty);
        }

        if (result.ImportedMailboxCount > 0)
        {
            parts.Add(Translator.WinoAccount_Management_ImportReloginReminder);
        }

        return string.Join(" ", parts);
    }
}
