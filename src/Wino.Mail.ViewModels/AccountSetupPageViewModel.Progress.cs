#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Validation;
using Wino.Mail.ViewModels.Data;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Models.Accounts;

namespace Wino.Mail.ViewModels;

/// <summary>Add account and the progress list, plus the paths out to Advanced setup.</summary>
public partial class AccountSetupPageViewModel
{
    private MailAccount? _createdAccount;
    private bool _isCreatedAccountSaved;
    private int _currentStepIndex;
    private string? _setupProtocolLog;

    public ObservableCollection<AccountSetupStepModel> Steps { get; } = [];

    [ObservableProperty]
    public partial string SenderName { get; set; } = string.Empty;

    /// <summary>
    /// The sender name sits under the password on the IMAP and Exchange password sign-in. A browser sign-in returns no
    /// display name for IMAP, so that route asks for it on the review step after signing in instead.
    /// </summary>
    public bool IsSendAsVisible => !IsLocalOnlyMode &&
                                   ((Route == AccountRoute.Imap && SelectedImapOption?.IsBrowser != true) ||
                                    (Route == AccountRoute.Exchange && !IsExchangeModernAuth)) &&
                                   Capabilities.IsMailEnabled;

    public bool IsReviewSendAsVisible => Step == AccountSetupStep.Review &&
                                         IsImapRoute &&
                                         _oauthSession != null &&
                                         Capabilities.IsMailEnabled;
    public bool IsAddedVisible => Phase == AccountSetupPhase.Added;
    public bool IsSetupFailedVisible => Phase == AccountSetupPhase.Failed;
    public bool HasSetupFailureDetails => IsSetupFailedVisible && !string.IsNullOrWhiteSpace(_setupProtocolLog);

    public string StepsTitle => Phase == AccountSetupPhase.Added ? Translator.AccountSetup_AddedTitle : Translator.AccountSetup_AddingTitle;

    public string AddedMessage => IsLocalOnlyMode || !(_createdAccount?.IsMailAccessGranted ?? false)
        ? string.Format(Translator.AccountSetup_AddedMessageLocal, _createdAccount?.Name ?? AccountName)
        : string.Format(Translator.AccountSetup_AddedMessage, _createdAccount?.Address ?? EffectiveAddress);

    private string EffectiveAddress => !string.IsNullOrWhiteSpace(_confirmedAddress)
        ? _confirmedAddress
        : EmailAddress?.Trim() ?? string.Empty;

    private string EffectiveSenderName => SenderName?.Trim() ?? string.Empty;

    private bool IsAddedFromFeatures => Phase == AccountSetupPhase.Features && IsAddedFromReview;

    /// <summary>
    /// Everything is validated: at least one app is on, and every account that needs a server is signed in with its
    /// checks passed. The IMAP route is signed in before its review; the other routes sign in after theirs.
    /// </summary>
    private bool CanAddAccount() => IsAddedFromFeatures
        ? Capabilities.HasAnyCapability && (!IsImapRoute || IsSignInValidated)
        : Phase == AccountSetupPhase.SignIn && IsSignInValidated;

    [RelayCommand(CanExecute = nameof(CanAddAccount))]
    private async Task AddAccountAsync()
    {
        if (!CanAddAccount())
            return;

        if (IsAddedFromFeatures && !ValidateFeatureSelection())
            return;

        // The name was derived after discovery or typed on the review step; a local account cannot get here without one.
        if (string.IsNullOrWhiteSpace(AccountName))
        {
            if (IsLocalOnlyMode)
                return;

            AccountName = EffectiveAddress;
        }

        await RunAddAccountAsync();
    }

    /// <summary>Back to where Add account was pressed: the review step, or the validated sign-in of the routes that sign in after it.</summary>
    private void ReturnToAddAccount()
        => Phase = IsAddedFromReview ? AccountSetupPhase.Features : AccountSetupPhase.SignIn;

    private async Task RunAddAccountAsync()
    {
        AccountSetupPlan plan;

        try
        {
            plan = BuildFinalPlan();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Building the account setup plan failed.");

            if (IsAddedFromFeatures)
                FeaturesError = ex.Message;
            else
                ShowFailure(Translator.AccountSetup_Failure_Title, ex.Message, InfoBarMessageType.Error, AccountSetupRetryAction.None);

            return;
        }

        CancelOperation();
        HideFailure();

        Steps.Clear();
        _currentStepIndex = 0;
        _setupProtocolLog = null;

        foreach (var step in _setupRunner.GetSteps(plan))
            Steps.Add(new AccountSetupStepModel { Kind = step.Kind, Title = step.Title });

        Phase = AccountSetupPhase.Adding;

        var result = await _setupRunner.RunAsync(
            plan,
            new StepUpdateHandler(ApplyStepUpdate),
            _dialogService.ShowServerCertificateTrustDialogAsync);

        _createdAccount = result.Account;
        _isCreatedAccountSaved = result.IsAccountSaved;

        // A saved account owns the sign-in now; leaving the page must not discard it.
        if (result.IsAccountSaved)
            ForgetHandedOffCredentials();

        if (result.IsCompleted && result.Account != null)
        {
            BuildResultRows();
            Phase = AccountSetupPhase.Added;
            OnPropertyChanged(nameof(AddedMessage));
            Messenger.Send(CreateAccountCreatedMessage(result.Account));
            ContinueImportAfterAdding(result.Account);
            return;
        }

        if (result.IsCanceled && !result.IsAccountSaved)
        {
            ReturnToAddAccount();
            return;
        }

        _setupProtocolLog = (result.Error as ImapValidationException)?.ProtocolLog;
        Phase = AccountSetupPhase.Failed;
    }

    [RelayCommand]
    private async Task TryAgainAsync()
    {
        if (_isCreatedAccountSaved && _createdAccount != null)
        {
            BuildResultRows();
            Phase = AccountSetupPhase.Added;
            OnPropertyChanged(nameof(AddedMessage));
            Messenger.Send(CreateAccountCreatedMessage(_createdAccount));
            ContinueImportAfterAdding(_createdAccount);
            return;
        }

        await RunAddAccountAsync();
    }

    [RelayCommand]
    private void GoBackFromFailure()
    {
        if (_isCreatedAccountSaved && _createdAccount != null)
        {
            Messenger.Send(CreateAccountCreatedMessage(_createdAccount));
            BuildResultRows();
            Phase = AccountSetupPhase.Added;
            ContinueImportAfterAdding(_createdAccount);
            return;
        }

        ReturnToAddAccount();
    }

    [RelayCommand]
    private async Task ShowSetupFailureDetailsAsync()
    {
        var protocolLog = _setupProtocolLog;
        if (string.IsNullOrWhiteSpace(protocolLog))
            return;

        await _dialogService.ShowImapValidationFailedDialogAsync(Translator.AccountSetup_FailureMessage, protocolLog);
    }

    private AccountSetupPlan BuildFinalPlan()
    {
        var accountName = AccountName?.Trim() ?? string.Empty;
        var colorHex = SelectedColor?.Hex ?? string.Empty;
        var range = EffectiveInitialSynchronizationRange;

        if (IsLocalOnlyMode || !Capabilities.RequiresRemoteService)
        {
            var calendarMode = Capabilities.CalendarMode == AccountCapabilityMode.Local
                ? ImapCalendarSupportMode.LocalOnly
                : ImapCalendarSupportMode.Disabled;

            return new AccountSetupPlan
            {
                Kind = AccountSetupKind.Imap,
                ProviderType = MailProviderType.IMAP4,
                SpecialImapProvider = SpecialImapProvider.None,
                AccountName = accountName,
                AccountColorHex = colorHex,
                InitialSynchronizationRange = range,
                IsMailAccessEnabled = false,
                IsCalendarAccessEnabled = Capabilities.IsCalendarEnabled,
                IsContactAccessEnabled = Capabilities.IsContactEnabled,
                IsTaskAccessEnabled = Capabilities.IsTaskEnabled,
                CalendarIntegrationSource = AccountIntegrationSource.Local,
                ContactIntegrationSource = AccountIntegrationSource.Local,
                TaskIntegrationSource = AccountIntegrationSource.Local,
                CalendarSupportMode = calendarMode,
                Imap = ImapAccountSetupData.CreateLocalOnly(accountName, calendarMode)
            };
        }

        if (IsNativeRoute)
        {
            var transientAccount = _transientAccount ?? throw new InvalidOperationException(Translator.AccountSetup_Failure_SignInTitle);
            var token = _nativeToken ?? throw new InvalidOperationException(Translator.AccountSetup_Failure_SignInTitle);
            var confirmedAddress = _confirmedAddress ?? throw new InvalidOperationException(Translator.AccountSetup_Failure_SignInTitle);

            return BuildNativePlan(new NativeSignInResult(transientAccount, token with { AccountAddress = confirmedAddress }));
        }

        if (IsExchangeRoute)
            return BuildExchangePlan(accountName, colorHex, range);

        var server = _pendingServer ?? throw new InvalidOperationException(Translator.AccountSetup_Failure_Title);
        server.DisplayName = EffectiveSenderName;

        return new AccountSetupPlan
        {
            Kind = AccountSetupKind.Imap,
            ProviderType = RouteProviderType,
            SpecialImapProvider = RouteSpecialImapProvider,
            ProviderName = ProviderLabel,
            AccountName = accountName,
            AccountColorHex = colorHex,
            InitialSynchronizationRange = range,
            IsMailAccessEnabled = Capabilities.IsMailEnabled,
            IsCalendarAccessEnabled = Capabilities.IsCalendarEnabled,
            IsContactAccessEnabled = Capabilities.IsContactEnabled,
            IsTaskAccessEnabled = Capabilities.IsTaskEnabled,
            CalendarIntegrationSource = ToIntegrationSource(Capabilities.CalendarMode),
            ContactIntegrationSource = ToIntegrationSource(Capabilities.ContactMode),
            TaskIntegrationSource = ToIntegrationSource(Capabilities.TaskMode),
            CalendarSupportMode = server.CalendarSupportMode,
            EmailAddress = EmailAddress?.Trim(),
            DisplayName = EffectiveSenderName,
            Imap = new ImapAccountSetupData
            {
                DisplayName = EffectiveSenderName,
                EmailAddress = EmailAddress?.Trim(),
                IsMailAccessGranted = Capabilities.IsMailEnabled,
                IsCalendarAccessGranted = server.CalendarSupportMode != ImapCalendarSupportMode.Disabled,
                ShouldAppendMessagesToSentFolder = !IsPop3Route,
                ServerInformation = server,
                OAuthSession = server.IncomingAuthenticationMethod == ImapAuthenticationMethod.OAuth2 ? _oauthSession : null
            }
        };
    }

    /// <summary>
    /// A step the list does not show keeps the previous step current, so its success or failure lands on the step the
    /// user last saw running (the progress page's rule).
    /// </summary>
    private void ApplyStepUpdate(AccountSetupStepUpdate update)
    {
        if (update.Status == AccountSetupStepStatus.InProgress)
        {
            for (var i = 0; i < Steps.Count; i++)
            {
                if (Steps[i].Kind != update.Kind)
                    continue;

                _currentStepIndex = i;
                Steps[i].Status = AccountSetupStepStatus.InProgress;
                return;
            }

            return;
        }

        if (_currentStepIndex >= Steps.Count)
            return;

        Steps[_currentStepIndex].Status = update.Status;

        if (update.Status == AccountSetupStepStatus.Failed)
            Steps[_currentStepIndex].ErrorMessage = update.ErrorMessage ?? string.Empty;
    }

    private void ForgetHandedOffCredentials()
    {
        _transientAccount = null;
        _nativeToken = null;
        _oauthSession = null;
        _grantedScopes = Array.Empty<string>();
        _exchangeTransientAccount = null;
    }

    #region Advanced setup

    /// <summary>
    /// Opens <c>ImapCalDavSettingsPage</c> in create mode with what this page found: the servers, the typed credential and
    /// the OAuth session, which Advanced setup owns from here. It saves through the wizard context and the progress page.
    /// </summary>
    [RelayCommand]
    private async Task OpenAdvancedSetupAsync()
    {
        CancelOperation();

        if (Route == AccountRoute.Exchange || (Phase == AccountSetupPhase.NotFound && IsExchangeRediscovery))
        {
            await OpenExchangeAdvancedSetupAsync();
            return;
        }

        var address = IsLocalOnlyMode ? string.Empty : EmailAddress?.Trim() ?? string.Empty;
        var isAddressValid = MailAccountAddressValidator.IsValid(address);
        var hasFeatures = _resolution != null && Phase is not (AccountSetupPhase.Identity or AccountSetupPhase.Resolving or AccountSetupPhase.NotFound);
        var isImapResolution = Route == AccountRoute.Imap && _resolution?.Imap?.IsFound == true;

        // Before anything says which servers exist, every app starts on this device, so no server address is required;
        // the Features step of Advanced setup can switch one to a server.
        var isMailEnabled = !hasFeatures || Capabilities.IsMailEnabled;
        var calendarMode = hasFeatures ? Capabilities.CalendarMode : AccountCapabilityMode.Local;
        var contactMode = hasFeatures ? Capabilities.ContactMode : AccountCapabilityMode.Local;
        var taskMode = hasFeatures ? Capabilities.TaskMode : AccountCapabilityMode.Local;

        var useOAuth = isImapResolution && _oauthSession != null && OAuthState == AccountSetupOAuthState.SignedIn;
        CustomServerInformation? server = null;

        if (isImapResolution)
        {
            try
            {
                server = _pendingServer ?? BuildImapServerInformation(useOAuth);
            }
            catch (Exception ex)
            {
                Log.Information("Advanced setup opens without the found servers ({ErrorType}).", ex.GetType().Name);
            }
        }

        server ??= GetImportedServerInformation(address) ?? GetOrganizationPresetServer(address);

        var specialProvider = isImapResolution ? RouteSpecialImapProvider : SpecialImapProvider.None;
        var isPop3 = IsPop3Route || _forcedChoice?.IsPop3 == true;
        var provider = isPop3
            ? _providerCatalog.GetAvailableProviders().FirstOrDefault(candidate => candidate.Type == MailProviderType.POP3)
            : FindProviderDetail(specialProvider);
        if (provider == null)
        {
            Log.Warning("Advanced setup has no IMAP provider entry to open with.");
            return;
        }

        var accountName = GetAdvancedAccountName();
        var calendarSupportMode = calendarMode switch
        {
            AccountCapabilityMode.Provider => ImapCalendarSupportMode.CalDav,
            AccountCapabilityMode.Local => ImapCalendarSupportMode.LocalOnly,
            _ => ImapCalendarSupportMode.Disabled
        };

        WizardContext.Reset();
        WizardContext.SelectedProvider = provider;
        WizardContext.AccountName = accountName;
        WizardContext.AccountColorHex = SelectedColor?.Hex ?? string.Empty;
        WizardContext.SelectedInitialSynchronizationRange = EffectiveInitialSynchronizationRange;
        WizardContext.IsMailAccessEnabled = isMailEnabled;
        WizardContext.IsCalendarAccessEnabled = calendarMode != AccountCapabilityMode.Off;
        WizardContext.IsContactAccessEnabled = contactMode != AccountCapabilityMode.Off;
        WizardContext.IsTaskAccessEnabled = taskMode != AccountCapabilityMode.Off;
        WizardContext.CalendarIntegrationSource = calendarMode == AccountCapabilityMode.Provider ? AccountIntegrationSource.Dav : AccountIntegrationSource.Local;
        WizardContext.ContactIntegrationSource = contactMode == AccountCapabilityMode.Provider ? AccountIntegrationSource.Dav : AccountIntegrationSource.Local;
        WizardContext.TaskIntegrationSource = taskMode == AccountCapabilityMode.Provider ? AccountIntegrationSource.Dav : AccountIntegrationSource.Local;
        WizardContext.CalendarSupportMode = calendarSupportMode;
        WizardContext.EmailAddress = address;
        WizardContext.DisplayName = EffectiveSenderName;
        WizardContext.AppSpecificPassword = useOAuth ? string.Empty : Password;
        WizardContext.RegionId = SelectedRegion?.Id ?? string.Empty;
        WizardContext.LoginAddress = IsLoginAddressVisible ? LoginAddress?.Trim() ?? string.Empty : string.Empty;

        var prefill = new ImapSetupPrefill
        {
            EmailAddress = address,
            SenderName = EffectiveSenderName,
            Password = useOAuth ? string.Empty : Password ?? string.Empty,
            SpecialImapProvider = specialProvider,
            LoginAddress = string.IsNullOrWhiteSpace(WizardContext.LoginAddress) ? null : WizardContext.LoginAddress,
            ServerInformation = server,
            CalDavServiceUrl = calendarMode == AccountCapabilityMode.Provider || taskMode == AccountCapabilityMode.Provider ? CalDavServiceUri?.ToString() : null,
            CardDavServiceUrl = contactMode == AccountCapabilityMode.Provider ? CardDavServiceUri?.ToString() : null,
            OAuthSession = useOAuth ? _oauthSession : null,
            StartOnServers = isAddressValid && (isImapResolution || Phase is AccountSetupPhase.NotFound or AccountSetupPhase.Resolving),
            // The IMAP route shows its apps on the review after signing in; the other routes show them before.
            StartOnFeatures = !hasFeatures || (IsImapRoute && Phase != AccountSetupPhase.Features)
        };

        // Advanced setup owns the session now and discards it if it is not saved; the rest of this attempt goes.
        if (prefill.OAuthSession != null)
            _oauthSession = null;

        await DiscardSignInAsync();
        ClearRoute();
        Phase = AccountSetupPhase.Identity;

        var creationResult = WizardContext.BuildAccountCreationDialogResult();
        var context = _hostMode == ProviderSelectionHostMode.SettingsAddAccount
            ? ImapCalDavSettingsNavigationContext.CreateForAddAccountMode(creationResult, prefill)
            : ImapCalDavSettingsNavigationContext.CreateForWizardMode(creationResult, prefill);

        Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.ImapCalDavSettingsPage_TitleCreate,
            WinoPage.ImapCalDavSettingsPage,
            context));
    }

    private IProviderDetail? FindProviderDetail(SpecialImapProvider specialProvider)
    {
        var providers = _providerCatalog.GetAvailableProviders();

        return providers.FirstOrDefault(provider => provider.Type == MailProviderType.IMAP4 && provider.SpecialImapProvider == specialProvider && specialProvider != SpecialImapProvider.None)
               ?? providers.FirstOrDefault(provider => provider.Type == MailProviderType.IMAP4 && provider.SpecialImapProvider == SpecialImapProvider.None);
    }

    /// <summary>
    /// Only a name the user typed. Advanced setup names the account after the address it is saved with when there is
    /// none, because the address may still change there.
    /// </summary>
    private string GetAdvancedAccountName() => AccountName?.Trim() ?? string.Empty;

    #endregion

    private void NotifyProgressLayoutChanged()
    {
        OnPropertyChanged(nameof(IsSendAsVisible));
        OnPropertyChanged(nameof(IsAddedVisible));
        OnPropertyChanged(nameof(IsSetupFailedVisible));
        OnPropertyChanged(nameof(HasSetupFailureDetails));
        OnPropertyChanged(nameof(StepsTitle));
    }

    /// <summary>Applies step updates on the thread the runner continues on, which is the caller's.</summary>
    private sealed class StepUpdateHandler(Action<AccountSetupStepUpdate> handler) : IProgress<AccountSetupStepUpdate>
    {
        public void Report(AccountSetupStepUpdate value) => handler(value);
    }
}
