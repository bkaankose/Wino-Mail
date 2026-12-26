using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.CardDav;
using Wino.Core.Domain.Models.Connectivity;
using Wino.Mail.ViewModels.Helpers;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Settings;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class AccountManagementViewModel : AccountManagementPageViewModelBase,
    IRecipient<AccountLayoutChanged>,
    IRecipient<AccountCreatedMessage>,
    IRecipient<AccountRemovedMessage>
{
    private readonly SemaphoreSlim _accountsReloadGate = new(1, 1);

    private readonly IWinoAccountDataSyncService _syncService;
    private readonly AppearanceSnapshotService _appearance;
    private readonly IWinoLogger _winoLogger;
    private readonly ISpecialImapProviderConfigResolver _specialImapProviderConfigResolver;
    private readonly ICalDavClient _calDavClient;
    private readonly IMicrosoftStoreService _storeService;
    private readonly IWinoAppStorePurchaseService? _appStorePurchases;
    private readonly IAppLockService _appLockService;
    private readonly ILinkBrowserService _linkBrowserService;

    public IMailDialogService MailDialogService { get; }

    private readonly ISynchronizationManager _synchronizationManager;

    public AccountManagementViewModel(IMessenger messenger, ISynchronizationManager synchronizationManager, IMailDialogService dialogService,
                                      INavigationService navigationService,
                                      IAccountService accountService,
                                      IKnownImapProviderCatalog providerCatalog,
                                      IWinoBillingService billingService,
                                      IWinoAccountProfileService winoAccountProfileService,
                                      IWinoAccountDataSyncService syncService,
                                      AppearanceSnapshotService appearance,
                                      IWinoLogger winoLogger,
                                      ISpecialImapProviderConfigResolver specialImapProviderConfigResolver,
                                      ICalDavClient calDavClient,
                                      IMicrosoftStoreService storeService,
                                      IAuthenticationProvider authenticationProvider,
                                      IPreferencesService preferencesService,
                                      IPlatformCapabilities platformCapabilities,
                                      IAppLockService appLockService,
                                      ILinkBrowserService linkBrowserService,
                                      IWinoAppStorePurchaseService? appStorePurchases = null) : base(messenger, dialogService, navigationService, accountService, providerCatalog, billingService, winoAccountProfileService, authenticationProvider, preferencesService, platformCapabilities)
    {
        _synchronizationManager = synchronizationManager;
        MailDialogService = dialogService;
        _syncService = syncService;
        _appearance = appearance;
        _winoLogger = winoLogger;
        _specialImapProviderConfigResolver = specialImapProviderConfigResolver;
        _calDavClient = calDavClient;
        _storeService = storeService;
        _appStorePurchases = appStorePurchases;
        _appLockService = appLockService;
        _linkBrowserService = linkBrowserService;
    }

    /// <summary>The App Store price line for Unlimited Accounts; empty outside App Store builds or until StoreKit answers.</summary>
    [ObservableProperty]
    public partial string AppStoreUnlimitedAccountsPriceText { get; set; } = string.Empty;

    public bool IsAppStoreRestoreAvailable => PlatformCapabilities.AppleAppStore && _appStorePurchases?.IsAvailable == true;

    [RelayCommand]
    private async Task RestoreAppStorePurchasesAsync()
    {
        if (!IsAppStoreRestoreAvailable || _appStorePurchases is null) return;

        await _appStorePurchases.RestoreAsync().ConfigureAwait(false);
        await ManageStorePurchasesAsync().ConfigureAwait(false);
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportLocalDataCommand))]
    [NotifyCanExecuteChangedFor(nameof(ImportLocalDataCommand))]
    public partial bool IsDataTransferInProgress { get; set; }

    [RelayCommand]
    private void CreateAccountGroup()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.AccountGroupDetailsPage_NewTitle,
                                                           WinoPage.MergedAccountDetailsPage,
                                                           new AccountGroupDetailsNavigationContext(null)));

    public async void Receive(AccountLayoutChanged message) => await InitializeAccountsAsync();

    // Platforms that add accounts in their own window leave this page open, so it does not reload on navigation.
    public async void Receive(AccountCreatedMessage message) => await InitializeAccountsAsync();

    public async void Receive(AccountRemovedMessage message) => await InitializeAccountsAsync();

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();

        Messenger.Register<AccountLayoutChanged>(this);
        Messenger.Register<AccountCreatedMessage>(this);
        Messenger.Register<AccountRemovedMessage>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();

        Messenger.Unregister<AccountLayoutChanged>(this);
        Messenger.Unregister<AccountCreatedMessage>(this);
        Messenger.Unregister<AccountRemovedMessage>(this);
    }

    [RelayCommand]
    private async Task AddNewAccountAsync()
    {
        if (IsAccountCreationBlocked)
        {
            // Nothing is sold on this platform (Android v1): explain the limit and where Plus and Pro are sold, without a purchase button.
            if (!PlatformCapabilities.Purchases)
            {
                await DialogService.ShowMessageAsync(string.Format(Translator.WinoPlan_AccountLimitMessage_NoPurchase, FREE_ACCOUNT_COUNT), Translator.DialogMessage_AccountLimitTitle, WinoCustomMessageDialogIcon.Warning);
                return;
            }

            await OfferPlanAsync(WinoPurchaseView.AccountLimit, WinoAddOnProductType.PLUS);
            return;
        }

        OpenAddAccountPage();
    }

    private void OpenAddAccountPage()
        => Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.WelcomeWizard_Step2Title,
            AccountSetupNavigation.GetAddAccountPage(PlatformCapabilities),
            ProviderSelectionNavigationContext.CreateForSettingsAddAccount()));

    public Task StartAddNewAccountAsync() => AddNewAccountAsync();

    /// <summary>
    /// Opens account setup once for each account the user picked from other mail clients. Nothing is added before the
    /// user finishes an account's setup.
    /// </summary>
    [RelayCommand]
    private async Task ImportFromOtherMailClientsAsync()
    {
        if (IsAccountCreationBlocked)
        {
            await AddNewAccountAsync();
            return;
        }

        var selected = await MailDialogService.ShowMailClientImportDialogAsync();
        if (selected is not { Count: > 0 })
            return;

        Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.MailClientImport_Title,
            WinoPage.AccountSetupPage,
            ProviderSelectionNavigationContext.CreateForImport(ProviderSelectionHostMode.SettingsAddAccount, selected)));
    }

    /// <summary>The Manage accounts panel's upgrade button sells Wino Plus, the plan that lifts the account limit.</summary>
    [RelayCommand]
    private Task PurchaseUnlimitedAccountAsync() => OfferPlanAsync(WinoPurchaseView.SingleOffer, WinoAddOnProductType.PLUS);

    /// <summary>The Manage accounts panel's Upgrade button: Plus and Pro for a free user, the Pro upgrade for a Plus owner.</summary>
    [RelayCommand]
    private async Task UpgradeAsync()
    {
        var plan = await GetPlanForUpgradeAsync();
        switch (plan.Plan)
        {
            case WinoPlan.Pro:
                DialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.WinoUpgradeDialog_AlreadyPro, InfoBarMessageType.Information);
                await ManageStorePurchasesAsync();
                break;
            case WinoPlan.Plus:
                await OfferPlanAsync(WinoPurchaseView.SingleOffer, WinoAddOnProductType.PLUS_UPGRADE);
                break;
            default:
                await OfferPlanAsync(WinoPurchaseView.Plans, WinoAddOnProductType.PLUS);
                break;
        }
    }

    private async Task<WinoPlanSnapshot> GetPlanForUpgradeAsync()
    {
        try
        {
            return await BillingService.GetPlanAsync();
        }
        catch (Exception ex)
        {
            _winoLogger.CaptureException(ex, nameof(GetPlanForUpgradeAsync));
            return new WinoPlanSnapshot(HasUnlimitedAccountProduct, false, Array.Empty<WinoOwnedStoreProduct>());
        }
    }

    /// <summary>
    /// Sells a plan in the purchase window. After a store purchase the window goes on: a Plus buyer can add the account
    /// at once. Stripe finishes in the browser, so that message stays an info bar.
    /// </summary>
    private async Task OfferPlanAsync(WinoPurchaseView view, WinoAddOnProductType productType)
    {
        var accounts = await AccountService.GetAccountsAsync();
        var result = await WinoPlanPurchase.OfferAsync(view, productType, accounts, new WinoPlanPurchaseContext(
            Messenger, PlatformCapabilities, MailDialogService, BillingService, WinoAccountProfileService, _storeService, _appStorePurchases, _winoLogger), reportStoreSuccess: false);

        if (result.Outcome == WinoPlanPurchaseOutcome.SignInRequired)
        {
            await ExecuteUIThread(() => NavigationService.Navigate(WinoPage.WinoAccountManagementPage));
            return;
        }

        if (!result.IsOwnedInStore)
            return;

        await ManageStorePurchasesAsync();
        if (result.Outcome != WinoPlanPurchaseOutcome.StorePurchased)
            return;

        var addAccount = await ExecuteUIThreadAsync(() => MailDialogService.ShowPurchaseCompletedAsync(
            new WinoPurchaseCompletion(result.Product, accounts, result.IsLinkPending)));
        if (addAccount)
            await ExecuteUIThread(OpenAddAccountPage);
    }

    private async Task ValidateSpecialImapConnectivityAsync(CustomServerInformation serverInformation)
    {
        while (true)
        {
            var connectivityResult = await _synchronizationManager
                .TestImapConnectivityAsync(serverInformation)
                .ConfigureAwait(false);

            if (!connectivityResult.IsCertificateUIRequired)
            {
                if (!connectivityResult.IsSuccess)
                    throw new InvalidOperationException(connectivityResult.FailedReason ?? Translator.IMAPSetupDialog_ConnectionFailedMessage);
                break;
            }

            await ServerCertificateTrustFlow.AcceptAsync(
                connectivityResult.CertificateFailure,
                connectivityResult.FailedReason,
                serverInformation,
                serverInformation.AccountId,
                ShowCertificatePromptAsync).ConfigureAwait(false);
        }

        if (serverInformation.CalendarSupportMode != ImapCalendarSupportMode.CalDav)
            return;

        if (string.IsNullOrWhiteSpace(serverInformation.CalDavServiceUrl))
            throw new InvalidOperationException(Translator.ImapCalDavSettingsPage_CalDavUrlRequired);

        while (true)
        {
            var settings = new CalDavConnectionSettings
            {
                ServiceUri = new Uri(serverInformation.CalDavServiceUrl, UriKind.Absolute),
                Username = serverInformation.CalDavUsername,
                Password = serverInformation.CalDavPassword,
                EndpointTrust = DavEndpointTrust.For(serverInformation, MailServerProtocol.CalDav)
            };

            try
            {
                await _calDavClient.DiscoverCalendarsAsync(settings).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ServerCertificateTrustFlow.TryGetFailure(ex, out var failure))
            {
                await ServerCertificateTrustFlow.AcceptAsync(
                    failure,
                    null,
                    serverInformation,
                    serverInformation.AccountId,
                    ShowCertificatePromptAsync).ConfigureAwait(false);
            }
        }
    }

    private Task<bool> ShowCertificatePromptAsync(ServerCertificateTrustPrompt prompt)
        => ExecuteUIThreadAsync(() => MailDialogService.ShowServerCertificateTrustDialogAsync(prompt));

    [RelayCommand]
    private void EditMergedAccounts(MergedAccountProviderDetailViewModel mergedAccountProviderDetailViewModel)
    {
        Messenger.Send(new BreadcrumbNavigationRequested(mergedAccountProviderDetailViewModel.MergedInbox.Name,
                                             WinoPage.MergedAccountDetailsPage,
                                             mergedAccountProviderDetailViewModel));
    }

    [RelayCommand(CanExecute = nameof(CanReorderAccounts))]
    private Task ReorderAccountsAsync() => MailDialogService.ShowAccountReorderDialogAsync(availableAccounts: Accounts);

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
                () => MailDialogService.PickFilePathAsync(suggestedFileName))
                .ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(exportPath))
            {
                return;
            }

            await ExecuteUIThread(() => IsDataTransferInProgress = true);

            var exportResult = await _syncService.ExportToFileAsync(new() { Appearance = _appearance.Capture() }, PromptSyncSecretAsync).ConfigureAwait(false);
            await File.WriteAllBytesAsync(exportPath, exportResult.Content).ConfigureAwait(false);

            DialogService.InfoBarMessage(
                Translator.GeneralTitle_Info,
                $"{BuildExportSuccessMessage(exportResult.ExportResult)} {string.Format(Translator.WinoAccount_Management_LocalDataSaved, exportPath)}",
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            DialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                WinoAccountApiErrorTranslator.Describe(ex),
                InfoBarMessageType.Error);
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
                () => MailDialogService.PickWindowsFileContentAsync(".winosnap"))
                .ConfigureAwait(false);

            if (fileContent.Length == 0)
            {
                return;
            }

            await ExecuteUIThread(() => IsDataTransferInProgress = true);

            var result = await _syncService.ImportFromFileAsync(fileContent, PromptSyncSecretAsync).ConfigureAwait(false);
            if (result.Appearance != null)
            {
                await ExecuteUIThread(() => _appearance.Apply(result.Appearance));
            }

            await InitializeAccountsAsync().ConfigureAwait(false);

            var messageType = result.FailedPreferenceCount > 0
                ? InfoBarMessageType.Warning
                : InfoBarMessageType.Success;

            DialogService.InfoBarMessage(
                result.FailedPreferenceCount > 0 ? Translator.GeneralTitle_Warning : Translator.GeneralTitle_Info,
                BuildImportMessage(result),
                messageType);
        }
        catch (JsonException)
        {
            DialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                Translator.WinoAccount_Management_LocalDataInvalidFile,
                InfoBarMessageType.Error);
        }
        catch (Exception ex)
        {
            DialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                WinoAccountApiErrorTranslator.Describe(ex),
                InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsDataTransferInProgress = false);
        }
    }

    private bool CanTransferLocalData() => !IsDataTransferInProgress;

    private Task<string?> PromptSyncSecretAsync(SyncSnapshotSecretRequest request)
        => ExecuteUIThreadAsync(() => MailDialogService.ShowWinoAccountSyncSecretDialogAsync(request));

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);

        Accounts.CollectionChanged -= AccountCollectionChanged;

        PropertyChanged -= PagePropertyChanged;
    }

    private void AccountCollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        ReorderAccountsCommand.NotifyCanExecuteChanged();
    }

    private void PagePropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StartupAccount) && StartupAccount != null)
        {
            PreferencesService.StartupEntityId = StartupAccount.StartupEntityId;
        }
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeAsync(mode, parameters);

    public async Task InitializeAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        Accounts.CollectionChanged -= AccountCollectionChanged;
        Accounts.CollectionChanged += AccountCollectionChanged;

        await InitializeAccountsAsync();

        // Returning here from the account must not forward into it again.
        if (mode != NavigationMode.Back && parameters is AccountDetailsNavigationContext accountDetailsContext)
        {
            NavigateToRequestedAccountDetails(accountDetailsContext);
        }

        PropertyChanged -= PagePropertyChanged;
        PropertyChanged += PagePropertyChanged;
    }

    public override async Task InitializeAccountsAsync()
    {
        // Reloads can overlap (navigation and account messages); each clears and refills the list.
        await _accountsReloadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ReloadAccountsAsync().ConfigureAwait(false);
        }
        finally
        {
            _accountsReloadGate.Release();
        }
    }

    private async Task ReloadAccountsAsync()
    {
        await ExecuteUIThread(() =>
        {
            StartupAccount = null;
            Accounts.Clear();
        }).ConfigureAwait(false);

        var accounts = await AccountService.GetAccountsAsync().ConfigureAwait(false);

        // Group accounts and display merged ones at the top.
        var groupedAccounts = accounts.GroupBy(a => a.MergedInboxId);

        await ExecuteUIThread(() =>
        {
            foreach (var accountGroup in groupedAccounts)
            {
                var mergedInboxId = accountGroup.Key;

                if (mergedInboxId == null)
                {
                    foreach (var account in accountGroup)
                    {
                        var accountDetails = GetAccountProviderDetails(account);

                        Accounts.Add(accountDetails);
                    }
                }
                else
                {
                    var mergedInbox = accountGroup.First(a => a.MergedInboxId == mergedInboxId).MergedInbox;

                    var holdingAccountProviderDetails = accountGroup.Select(a => GetAccountProviderDetails(a)).ToList();
                    var mergedAccountViewModel = new MergedAccountProviderDetailViewModel(mergedInbox, holdingAccountProviderDetails);

                    Accounts.Add(mergedAccountViewModel);
                }
            }

            // Handle startup entity.
            if (PreferencesService.StartupEntityId != null)
            {
                StartupAccount = Accounts.FirstOrDefault(a => a.StartupEntityId == PreferencesService.StartupEntityId);
            }
        });


        await ManageStorePurchasesAsync().ConfigureAwait(false);

        if (IsAppStoreRestoreAvailable && _appStorePurchases is not null)
        {
            var price = await _appStorePurchases.GetDisplayPriceAsync(WinoAddOnProductType.PLUS).ConfigureAwait(false);
            await ExecuteUIThread(() => AppStoreUnlimitedAccountsPriceText = price is null
                ? string.Empty
                : string.Format(Translator.WinoAccount_Management_UnlimitedAppStorePrice, price));
        }
    }

    private static string BuildExportSuccessMessage(Wino.Core.Domain.Models.Accounts.WinoAccountSyncExportResult result)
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

    private static string BuildImportMessage(Wino.Core.Domain.Models.Accounts.WinoAccountSyncImportResult result)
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
