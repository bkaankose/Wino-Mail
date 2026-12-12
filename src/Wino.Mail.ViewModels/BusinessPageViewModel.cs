#nullable enable
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Models.Launch;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Organizations;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.ViewModels.Common;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Settings -> Business: the user's Wino Team or Wino Business organization, their role and the policies that apply on this device.
/// Nothing is edited here; admins open the website.
/// </summary>
public partial class BusinessPageViewModel : CoreBaseViewModel,
    IRecipient<OrganizationStateChangedMessage>,
    IRecipient<OrganizationDirectoryChangedMessage>,
    IRecipient<OrganizationDeviceReportedMessage>,
    IRecipient<AccountCreatedMessage>,
    IRecipient<AccountRemovedMessage>
{
    private readonly IWinoOrganizationService _organizationService;
    private readonly IWinoAccountSessionService _sessions;
    private readonly IExternalLauncher _externalLauncher;
    private readonly IMailDialogService _dialogService;
    private readonly IAccountService? _accountService;
    private readonly IOrganizationDirectory? _directory;
    private readonly ISynchronizationManager? _synchronizationManager;
    private readonly INotificationBuilder? _notificationBuilder;
    private OrganizationState _state = OrganizationState.None;
    private bool _isSessionExpired;
    private List<MailAccount> _offboardingAccounts = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut), nameof(IsWithoutOrganization), nameof(ShowsWorkEmailSwitch))]
    public partial bool IsSignedIn { get; set; }

    public bool IsSignedOut => !IsSignedIn && !IsSessionExpired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithoutOrganization), nameof(IsRegularMember), nameof(ShowsWorkEmailSwitch))]
    public partial bool HasOrganization { get; set; }

    public bool IsWithoutOrganization => IsSignedIn && !HasOrganization;

    /// <summary>A personal Wino Account can switch to a work email; the dialog asks before it replaces the signed-in account.</summary>
    public bool ShowsWorkEmailSwitch => IsWithoutOrganization && !IsBusinessIdentity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRegularMember))]
    public partial bool IsAdmin { get; set; }

    public bool IsRegularMember => HasOrganization && !IsAdmin;

    [ObservableProperty]
    public partial string OrganizationName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RoleText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SeatText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SeatHeaderText { get; set; } = Translator.Business_SeatsHeader;

    [ObservableProperty]
    public partial string ManagedByText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsInactive { get; set; }

    /// <summary>An admin turned this member's account off; nothing of the organization applies.</summary>
    [ObservableProperty]
    public partial bool HasAccessDisabled { get; set; }

    [ObservableProperty]
    public partial string AccessDisabledText { get; set; } = string.Empty;

    /// <summary>
    /// A work email identity buys nothing and can't start a Team, so the page offers no plans; without an organization it
    /// says to ask an admin instead.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsWorkEmailSwitch))]
    public partial bool IsBusinessIdentity { get; set; }

    public bool ShowsPlanOffers => !IsBusinessIdentity;

    [ObservableProperty]
    public partial string NoOrganizationDescription { get; set; } = Translator.Business_NoOrganizationDescription;

    [ObservableProperty]
    public partial bool HasOverdueInvoice { get; set; }

    [ObservableProperty]
    public partial string OverdueInvoiceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OverdueInvoiceActionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AiPolicyText { get; set; } = string.Empty;


    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoCompanySignature))]
    [NotifyCanExecuteChangedFor(nameof(ApplyCompanySignatureCommand))]
    public partial bool HasCompanySignature { get; set; }

    public bool HasNoCompanySignature => HasOrganization && !HasCompanySignature;

    /// <summary>What admins see about the member; a Wino Team has no device reports, so it names less.</summary>
    [ObservableProperty]
    public partial string AdminVisibilityText { get; set; } = Translator.Business_AdminVisibility;

    [ObservableProperty]
    public partial bool IsRefreshFailed { get; set; }

    [ObservableProperty]
    public partial bool HasPendingInvites { get; set; }

    [ObservableProperty]
    public partial string PendingInvitesText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(ApplyCompanySignatureCommand), nameof(RemoveCompanyAccountsCommand))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool HasAnnouncement { get; set; }

    [ObservableProperty]
    public partial string AnnouncementText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasAnnouncementLink { get; set; }

    [ObservableProperty]
    public partial bool HasSupportContact { get; set; }

    [ObservableProperty]
    public partial string SupportDescription { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SupportEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSupportEmail { get; set; }

    [ObservableProperty]
    public partial string SupportPhone { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSupportPhone { get; set; }

    [ObservableProperty]
    public partial bool HasSupportLink { get; set; }

    [ObservableProperty]
    public partial string AccountDomainsPolicyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDisallowedAccounts { get; set; }

    [ObservableProperty]
    public partial string DisallowedAccountsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BackupPolicyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DirectoryPolicyText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasJoinOffer { get; set; }

    [ObservableProperty]
    public partial string JoinOfferTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string JoinOfferText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string JoinOfferButtonText { get; set; } = Translator.Business_Join_Open;

    /// <summary>The Wino Account session expired; cached policies still apply until the user signs in again.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedOut))]
    public partial bool IsSessionExpired { get; set; }

    [ObservableProperty]
    public partial bool HasOffboarding { get; set; }

    [ObservableProperty]
    public partial string OffboardingTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OffboardingAccountsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string OffboardingManualText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasOffboardingManualAccounts { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCompanyAccountsCommand))]
    public partial bool HasOffboardingAccounts { get; set; }

    [ObservableProperty]
    public partial bool HasFooter { get; set; }

    [ObservableProperty]
    public partial string FooterScopeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FooterText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSignatureGroup { get; set; }

    [ObservableProperty]
    public partial string SignatureGroupText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasGetStarted { get; set; }

    [ObservableProperty]
    public partial string WelcomeTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WelcomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasWelcomeLink { get; set; }

    [ObservableProperty]
    public partial bool IsAccountStepVisible { get; set; }

    [ObservableProperty]
    public partial bool IsAccountStepDone { get; set; }

    [ObservableProperty]
    public partial string AccountStepText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAppLockStepVisible { get; set; }

    [ObservableProperty]
    public partial bool IsAppLockStepDone { get; set; }

    [ObservableProperty]
    public partial string AppLockStepText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsSignatureStepVisible { get; set; }

    [ObservableProperty]
    public partial bool IsDetailsStepDone { get; set; }

    [ObservableProperty]
    public partial string DetailsStepText { get; set; } = string.Empty;

    private const string GetStartedHiddenKey = "OrganizationGetStartedHidden";
    private static readonly TimeSpan GetStartedPeriod = TimeSpan.FromDays(30);
    private readonly IAppLockService? _appLockService;
    private readonly IConfigurationService? _configurationService;
    private readonly IActivationStateService? _activationStateService;
    private bool _hasWorkAccount;
    private int _disallowedAccountCount;

    // Managed on this device: one card per settings area, shown only while the organization manages something there.

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIntelligenceManaged))]
    public partial string IntelligenceManagedText { get; set; } = string.Empty;

    public bool HasIntelligenceManaged => IntelligenceManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAppLockManaged))]
    public partial string AppLockManagedText { get; set; } = string.Empty;

    public bool HasAppLockManaged => AppLockManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrivacyManaged))]
    public partial string PrivacyManagedText { get; set; } = string.Empty;

    public bool HasPrivacyManaged => PrivacyManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotificationsManaged))]
    public partial string NotificationsManagedText { get; set; } = string.Empty;

    public bool HasNotificationsManaged => NotificationsManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountsManaged))]
    public partial string AccountsManagedText { get; set; } = string.Empty;

    public bool HasAccountsManaged => AccountsManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackupManaged))]
    public partial string BackupManagedText { get; set; } = string.Empty;

    public bool HasBackupManaged => BackupManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSignatureManaged))]
    public partial string SignatureManagedText { get; set; } = string.Empty;

    public bool HasSignatureManaged => SignatureManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessageListManaged))]
    public partial string MessageListManagedText { get; set; } = string.Empty;

    public bool HasMessageListManaged => MessageListManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOutgoingManaged))]
    public partial string OutgoingManagedText { get; set; } = string.Empty;

    public bool HasOutgoingManaged => OutgoingManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIncomingManaged))]
    public partial string IncomingManagedText { get; set; } = string.Empty;

    public bool HasIncomingManaged => IncomingManagedText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDirectoryManaged))]
    public partial string DirectoryManagedText { get; set; } = string.Empty;

    public bool HasDirectoryManaged => DirectoryManagedText.Length > 0;

    [ObservableProperty]
    public partial bool HasNothingManaged { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPolicyGroups))]
    public partial string PolicyGroupsText { get; set; } = string.Empty;

    public bool HasPolicyGroups => PolicyGroupsText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastPolicyChange))]
    public partial string LastPolicyChangeText { get; set; } = string.Empty;

    public bool HasLastPolicyChange => LastPolicyChangeText.Length > 0;

    public string NothingManagedText => Translator.Business_ManagedSettingsNone;

    // This device: what the last device report contained, and the status admins see. Business only.
    [ObservableProperty]
    public partial bool HasDeviceCompliance { get; set; }

    [ObservableProperty]
    public partial string DeviceSummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DeviceReportedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DeviceStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsDeviceAttention { get; set; }

    [ObservableProperty]
    public partial string LastCheckedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLastChecked { get; set; }

    [ObservableProperty]
    public partial string ReportAddressText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasReportAddress { get; set; }

    /// <summary>The organization takes reports of suspicious mail, so the page lists the member's own reports.</summary>
    [ObservableProperty]
    public partial bool HasReportsCard { get; set; }

    [ObservableProperty]
    public partial string ReportsDescription { get; set; } = string.Empty;

    /// <summary>The member's last reports, one per line, with IT's verdict; empty text shows the empty message instead.</summary>
    [ObservableProperty]
    public partial string ReportsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasReports { get; set; }

    /// <summary>Shown when the list is empty: "no reports", or that the list couldn't be loaded.</summary>
    [ObservableProperty]
    public partial string ReportsEmptyText { get; set; } = Translator.Business_Reports_Empty;

    [ObservableProperty]
    public partial bool HasPracticeNotice { get; set; }

    [ObservableProperty]
    public partial string PracticeNoticeText { get; set; } = string.Empty;

    private readonly IWinoAccountApiClient? _apiClient;

    public BusinessPageViewModel(IMessenger messenger,
                                 IWinoOrganizationService organizationService,
                                 IWinoAccountSessionService sessions,
                                 IExternalLauncher externalLauncher,
                                 IMailDialogService dialogService,
                                 IAccountService? accountService = null,
                                 IOrganizationDirectory? directory = null,
                                 ISynchronizationManager? synchronizationManager = null,
                                 INotificationBuilder? notificationBuilder = null,
                                 IAppLockService? appLockService = null,
                                 IConfigurationService? configurationService = null,
                                 IActivationStateService? activationStateService = null,
                                 IWinoAccountApiClient? apiClient = null,
                                 IPlatformCapabilities? capabilities = null) : base(messenger)
    {
        _capabilities = capabilities;
        _apiClient = apiClient;
        _activationStateService = activationStateService;
        _appLockService = appLockService;
        _configurationService = configurationService;
        _synchronizationManager = synchronizationManager;
        _notificationBuilder = notificationBuilder;
        _accountService = accountService;
        _directory = directory;
        _organizationService = organizationService;
        _sessions = sessions;
        _externalLauncher = externalLauncher;
        _dialogService = dialogService;

        Apply(_organizationService.Current);
    }

    private readonly IPlatformCapabilities? _capabilities;

    /// <summary>The head has the App lock settings page, so the app lock rows can open it.</summary>
    public bool CanOpenAppLockPage => _capabilities is null || SettingsPageAvailability.IsAvailable(WinoPage.AppLockPage, _capabilities);

    /// <summary>
    /// Links that pay or buy on the website ("Pay the invoice", "Open billing", "Start a team") are offered; App Store
    /// builds hide them. "Manage on the website" stays for admins.
    /// </summary>
    public bool ShowsWebPurchaseLinks => _capabilities?.AppleAppStore != true;

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        _ = RefreshAsync();
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<OrganizationStateChangedMessage>(this);
        Messenger.Register<OrganizationDirectoryChangedMessage>(this);
        Messenger.Register<OrganizationDeviceReportedMessage>(this);
        Messenger.Register<AccountCreatedMessage>(this);
        Messenger.Register<AccountRemovedMessage>(this);
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<OrganizationStateChangedMessage>(this);
        Messenger.Unregister<OrganizationDirectoryChangedMessage>(this);
        Messenger.Unregister<OrganizationDeviceReportedMessage>(this);
        Messenger.Unregister<AccountCreatedMessage>(this);
        Messenger.Unregister<AccountRemovedMessage>(this);
    }

    public void Receive(OrganizationStateChangedMessage message) => _ = ApplyChangedStateAsync(message.State);

    public void Receive(OrganizationDirectoryChangedMessage message) => _ = ExecuteUIThread(() => Apply(_state));

    public void Receive(OrganizationDeviceReportedMessage message) => _ = ExecuteUIThread(() =>
    {
        ApplyDevice(_state);
        ApplyGetStarted(_state);
    });

    public void Receive(AccountCreatedMessage message) => _ = ApplyChangedStateAsync(_state);

    public void Receive(AccountRemovedMessage message) => _ = ApplyChangedStateAsync(_state);

    /// <summary>A refresh elsewhere changed the state: the account lists the page shows are worked out again too.</summary>
    private async Task ApplyChangedStateAsync(OrganizationState state)
    {
        try
        {
            var disallowed = await CountDisallowedAccountsAsync(state).ConfigureAwait(false);
            var offboardingAccounts = await GetOffboardingAccountsAsync().ConfigureAwait(false);
            var hasWorkAccount = await HasWorkAccountAsync(state).ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                _offboardingAccounts = offboardingAccounts;
                _hasWorkAccount = hasWorkAccount;
                Apply(state);
                ApplyDisallowedAccounts(state, disallowed);
            });
        }
        catch (Exception)
        {
            await ExecuteUIThread(() => Apply(state));
        }
    }

    private bool CanRefresh() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            var session = await _sessions.CaptureAsync().ConfigureAwait(false);
            var state = await _organizationService.RefreshAsync(force: true).ConfigureAwait(false);
            var disallowed = await CountDisallowedAccountsAsync(state).ConfigureAwait(false);
            var offboardingAccounts = await GetOffboardingAccountsAsync().ConfigureAwait(false);
            var hasWorkAccount = await HasWorkAccountAsync(state).ConfigureAwait(false);
            var sessionAfterRefresh = await _sessions.CaptureAsync().ConfigureAwait(false);
            var isExpired = session?.IsInvalid == true || sessionAfterRefresh?.IsInvalid == true;
            var signedIn = sessionAfterRefresh is not null && !isExpired;
            await ExecuteUIThread(() =>
            {
                _isSessionExpired = isExpired;
                _offboardingAccounts = offboardingAccounts;
                _hasWorkAccount = hasWorkAccount;
                Apply(state);
                IsSignedIn = signedIn;
                IsRefreshFailed = signedIn && _organizationService.LastRefreshFailed;
                ApplyDisallowedAccounts(state, disallowed);
            });

            await LoadReportsAsync(state).ConfigureAwait(false);
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    /// <summary>The member's last reports with IT's verdicts. Read only when the page opens; a failure keeps the old list.</summary>
    private async Task LoadReportsAsync(OrganizationState state)
    {
        if (_apiClient == null || !state.IsReportPortalOn)
            return;

        try
        {
            var envelope = await _apiClient.GetOrganizationReportsAsync().ConfigureAwait(false);
            if (!envelope.IsSuccess || envelope.Result == null)
            {
                await ShowReportsLoadFailedAsync();
                return;
            }

            var lines = envelope.Result
                .OrderByDescending(report => report.CreatedUtc)
                .Take(20)
                .Select(report => string.Format(
                    Translator.Business_Reports_Item,
                    report.CreatedUtc.ToLocalTime().ToString("d", CultureInfo.CurrentCulture),
                    string.IsNullOrWhiteSpace(report.Subject) ? report.SenderAddress : report.Subject,
                    ReportVerdictNames.For(report.Verdict)))
                .ToList();

            await ExecuteUIThread(() =>
            {
                ReportsText = string.Join(Environment.NewLine, lines);
                HasReports = lines.Count > 0;
                ReportsEmptyText = Translator.Business_Reports_Empty;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Serilog.Log.Warning(ex, "Could not load the member's reports.");
            await ShowReportsLoadFailedAsync();
        }
    }

    /// <summary>Keeps a list already shown; with none, says it couldn't be loaded instead of "no reports".</summary>
    private Task ShowReportsLoadFailedAsync()
        => ExecuteUIThread(() =>
        {
            if (!HasReports)
                ReportsEmptyText = Translator.Business_Reports_LoadFailed;
        });

    [RelayCommand]
    private Task OpenManagementAsync() => _externalLauncher.LaunchUriAsync(_organizationService.ManagementUri);

    [RelayCommand]
    private Task LearnMoreAsync() => _externalLauncher.LaunchUriAsync(_organizationService.ManagementUri);

    [RelayCommand]
    private Task OpenOverdueInvoiceAsync()
        => _externalLauncher.LaunchUriAsync(_state.OverdueInvoiceUri ?? _organizationService.BillingUri);

    private async Task<int> CountDisallowedAccountsAsync(OrganizationState state)
    {
        if (!state.RestrictAccountDomains || _accountService is null)
            return 0;

        try
        {
            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            return accounts.Count(account => !state.IsAccountAddressAllowed(account.Address));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    private void ApplyDisallowedAccounts(OrganizationState state, int count)
    {
        _disallowedAccountCount = count;
        HasDisallowedAccounts = count > 0;
        DisallowedAccountsText = count > 0
            ? string.Format(Translator.Business_AccountDomain_ExistingWarning, count, state.OrganizationName)
            : string.Empty;
        ApplyDevice(state);
    }

    private async Task<bool> HasWorkAccountAsync(OrganizationState state)
    {
        if (state.InternalDomains.Count == 0 || _accountService is null)
            return false;

        try
        {
            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            return accounts.Any(account => OrganizationState.IsAddressOnDomains(account.Address, state.InternalDomains));
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string GetStartedHiddenId(OrganizationState state)
        => $"{state.WinoAccountId}:{state.Organization?.Id}";

    /// <summary>The Get started card shows for 30 days after joining, until the member hides it.</summary>
    private void ApplyGetStarted(OrganizationState state)
    {
        var joined = state.JoinedUtc;
        var hidden = _configurationService?.Get(GetStartedHiddenKey, string.Empty) == GetStartedHiddenId(state);
        HasGetStarted = state.IsActive && joined is not null && DateTimeOffset.UtcNow - joined.Value < GetStartedPeriod && !hidden;
        if (!HasGetStarted)
            return;

        var welcome = state.Welcome;
        WelcomeTitle = string.Format(Translator.Business_Welcome_Title, state.OrganizationName);
        WelcomeText = string.IsNullOrWhiteSpace(welcome?.Text) ? Translator.Business_Welcome_Default : welcome!.Text!;
        HasWelcomeLink = Uri.TryCreate(welcome?.Url, UriKind.Absolute, out _);

        IsAccountStepVisible = state.InternalDomains.Count > 0;
        IsAccountStepDone = _hasWorkAccount;
        AccountStepText = _hasWorkAccount ? Translator.Business_GetStarted_AccountDone : Translator.Business_GetStarted_Account;

        IsAppLockStepVisible = state.RequireAppLock && _appLockService?.IsSupported != false;
        IsAppLockStepDone = _appLockService?.IsEnabled == true;
        AppLockStepText = IsAppLockStepDone
            ? Translator.Business_GetStarted_AppLockDone
            : string.Format(Translator.Business_GetStarted_AppLock, state.OrganizationName);

        IsSignatureStepVisible = state.CompanySignatureHtml is not null && !state.SignatureIsDefault;

        IsDetailsStepDone = state.IsProfileComplete;
        DetailsStepText = state.IsProfileComplete ? Translator.Business_GetStarted_DetailsDone : Translator.Business_GetStarted_Details;
    }

    [RelayCommand]
    private void HideGetStarted()
    {
        _configurationService?.Set(GetStartedHiddenKey, GetStartedHiddenId(_state));
        HasGetStarted = false;
    }

    [RelayCommand]
    private Task OpenWelcomeLinkAsync()
        => Uri.TryCreate(_state.Welcome?.Url, UriKind.Absolute, out var uri) ? _externalLauncher.LaunchUriAsync(uri) : Task.CompletedTask;

    [RelayCommand]
    private void AddWorkAccount() => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.ManageAccountsPage));

    [RelayCommand]
    private void OpenAppLock() => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.AppLockPage));

    [RelayCommand]
    private Task OpenMyDetailsAsync() => _externalLauncher.LaunchUriAsync(_organizationService.ManagementUri);

    [RelayCommand]
    private Task OpenAnnouncementAsync()
        => Uri.TryCreate(_state.Announcement?.Url, UriKind.Absolute, out var uri) ? _externalLauncher.LaunchUriAsync(uri) : Task.CompletedTask;

    /// <summary>Writes to IT support in Wino's own composer; the system mail handler is only the fallback.</summary>
    [RelayCommand]
    private Task ContactSupportAsync()
    {
        if (string.IsNullOrWhiteSpace(_state.Support?.Email))
            return Task.CompletedTask;

        var mailto = "mailto:" + Uri.EscapeDataString(_state.Support!.Email!.Trim());
        if (_activationStateService is null)
            return _externalLauncher.LaunchUriAsync(new Uri(mailto));

        _activationStateService.MailToUri = new MailToUri(mailto);
        Messenger.Send(new MailtoProtocolMessageRequested());
        return Task.CompletedTask;
    }

    /// <summary>Opens the settings page that enforces a managed area; <paramref name="area"/> names the card.</summary>
    [RelayCommand]
    private void OpenManagedPage(string? area)
    {
        WinoPage? page = area switch
        {
            "Intelligence" => WinoPage.WinoAccountManagementPage,
            "AppLock" => WinoPage.AppLockPage,
            "Privacy" => WinoPage.PrivacySecurityPage,
            "Notifications" => WinoPage.NotificationSettingsPage,
            "Accounts" => WinoPage.ManageAccountsPage,
            "Backup" => WinoPage.BackupRestorePage,
            "Signature" => WinoPage.SignatureManagementPage,
            "MessageList" => WinoPage.MessageListPage,
            _ => null
        };

        if (page is { } target)
            Messenger.Send(new SettingsRootNavigationRequested(target));
    }

    [RelayCommand]
    private Task OpenSupportLinkAsync()
        => Uri.TryCreate(_state.Support?.Url, UriKind.Absolute, out var uri) ? _externalLauncher.LaunchUriAsync(uri) : Task.CompletedTask;

    /// <summary>The join offer and the pending invitations open the work email dialog on its join step.</summary>
    [RelayCommand]
    private async Task OpenJoinAsync()
    {
        await _dialogService.ShowBusinessSignInDialogAsync(openAtJoinStep: true);
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task SignInWithWorkEmailAsync()
    {
        if (await _dialogService.ShowBusinessSignInDialogAsync() is not null)
            await RefreshAsync();
    }

    private async Task<List<MailAccount>> GetOffboardingAccountsAsync()
    {
        if (_organizationService.Offboarding is not { Domains: { Count: > 0 } domains } || _accountService is null)
            return [];

        try
        {
            var accounts = await _accountService.GetAccountsAsync().ConfigureAwait(false);
            return accounts.Where(account => OrganizationState.IsAddressOnDomains(account.Address, domains)).ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static bool IsRemovableTogether(MailAccount account)
        => !account.IsLocalOnly && account.ProviderType != MailProviderType.POP3;

    private void ApplyOffboarding()
    {
        var notice = _organizationService.Offboarding;
        HasOffboarding = notice is not null && !_state.IsMember;
        if (!HasOffboarding)
        {
            OffboardingTitle = OffboardingAccountsText = OffboardingManualText = string.Empty;
            HasOffboardingAccounts = HasOffboardingManualAccounts = false;
            return;
        }

        var organizationName = notice!.OrganizationName ?? string.Empty;
        var removable = _offboardingAccounts.Where(IsRemovableTogether).ToList();
        var manual = _offboardingAccounts.Where(account => !IsRemovableTogether(account)).ToList();

        OffboardingTitle = string.Format(Translator.Business_Offboarding_Title, organizationName);
        HasOffboardingAccounts = removable.Count > 0;
        HasOffboardingManualAccounts = manual.Count > 0;
        OffboardingAccountsText = removable.Count > 0
            ? string.Format(Translator.Business_Offboarding_Accounts, organizationName, string.Join(", ", removable.Select(account => account.Address)))
            : string.Format(Translator.Business_Offboarding_NoAccounts, organizationName);
        OffboardingManualText = manual.Count > 0
            ? string.Format(Translator.Business_Offboarding_Manual, string.Join(", ", manual.Select(account => account.Address)))
            : string.Empty;
    }

    private bool CanRemoveCompanyAccounts() => HasOffboardingAccounts && !IsBusy && _synchronizationManager is not null && _accountService is not null;

    /// <summary>
    /// Removes the accounts on the former organization's domains after a confirmation that names each address. Mail at
    /// the mail provider is not touched. POP3 and local-only accounts are never removed here.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRemoveCompanyAccounts))]
    private async Task RemoveCompanyAccountsAsync()
    {
        var accounts = _offboardingAccounts.Where(IsRemovableTogether).ToList();
        if (accounts.Count == 0 || _synchronizationManager is null || _accountService is null)
            return;

        var addresses = string.Join(", ", accounts.Select(account => account.Address));
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.Business_Offboarding_ConfirmMessage, addresses),
            accounts.Count == 1 ? Translator.Business_Offboarding_ConfirmTitleOne : string.Format(Translator.Business_Offboarding_ConfirmTitle, accounts.Count),
            Translator.Buttons_Delete);
        if (!confirmed)
            return;

        IsBusy = true;
        var removed = 0;
        try
        {
            foreach (var account in accounts)
            {
                try
                {
                    await _synchronizationManager.DestroySynchronizerAsync(account.Id).ConfigureAwait(false);
                    await _accountService.DeleteAccountAsync(account).ConfigureAwait(false);
                    removed++;
                }
                catch (Exception)
                {
                    var remaining = string.Join(", ", accounts.Skip(removed).Select(item => item.Address));
                    _dialogService.InfoBarMessage(Translator.GeneralTitle_Error,
                        string.Format(Translator.Business_Offboarding_Failed, remaining), InfoBarMessageType.Error);
                    break;
                }
            }

            if (_notificationBuilder is not null)
                await _notificationBuilder.UpdateTaskbarIconBadgeAsync().ConfigureAwait(false);

            if (removed == accounts.Count)
            {
                _dialogService.InfoBarMessage(Translator.Info_AccountDeletedTitle,
                    removed == 1 ? Translator.Business_Offboarding_RemovedOne : string.Format(Translator.Business_Offboarding_Removed, removed), InfoBarMessageType.Success);

                if (!_offboardingAccounts.Any(account => !IsRemovableTogether(account)))
                    _organizationService.DismissOffboarding();
            }
        }
        finally
        {
            var refreshed = await GetOffboardingAccountsAsync().ConfigureAwait(false);
            await ExecuteUIThread(() =>
            {
                _offboardingAccounts = refreshed;
                IsBusy = false;
                ApplyOffboarding();
            });
        }
    }

    [RelayCommand]
    private void KeepCompanyAccounts()
    {
        _organizationService.DismissOffboarding();
        ApplyOffboarding();
    }

    [RelayCommand]
    private void SignIn() => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.WinoAccountManagementPage));

    private bool CanApplyCompanySignature() => HasCompanySignature && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanApplyCompanySignature))]
    private async Task ApplyCompanySignatureAsync()
    {
        IsBusy = true;
        try
        {
            var count = await _organizationService.ApplyCompanySignatureToAllAccountsAsync().ConfigureAwait(false);
            _dialogService.InfoBarMessage(Translator.Business_CompanySignatureName,
                count == 1 ? Translator.Business_CompanySignatureAppliedOne : string.Format(Translator.Business_CompanySignatureApplied, count), InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            await ExecuteUIThread(() => IsBusy = false);
        }
    }

    private static string Lines(params string?[] lines)
    {
        var present = lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToList();
        return present.Count == 0 ? string.Empty : "• " + string.Join(Environment.NewLine + "• ", present);
    }

    private static string? When(bool condition, string text) => condition ? text : null;

    /// <summary>Groups every managed setting under the settings area that enforces it.</summary>
    private void ApplyManagedAreas(OrganizationState state)
    {
        if (!state.IsActive)
        {
            IntelligenceManagedText = AppLockManagedText = PrivacyManagedText = NotificationsManagedText = string.Empty;
            AccountsManagedText = BackupManagedText = SignatureManagedText = MessageListManagedText = string.Empty;
            OutgoingManagedText = IncomingManagedText = DirectoryManagedText = string.Empty;
            PolicyGroupsText = string.Empty;
            LastPolicyChangeText = string.Empty;
            HasNothingManaged = false;
            return;
        }

        IntelligenceManagedText = Lines(AiPolicyText);
        AppLockManagedText = Lines(
            When(state.RequireAppLock, $"{Translator.Business_Policy_AppLock}: {Translator.Business_Policy_Required}"),
            When(state.IsAppLockBlocking, Translator.Business_Policy_AppLockBlock));
        PrivacyManagedText = Lines(
            When(state.BlockRemoteContent, $"{Translator.Business_Policy_RemoteContent}: {Translator.Business_Policy_RemoteContentBlocked}"),
            When(state.ConfirmLinks, Translator.Business_Managed_ConfirmLinks),
            When(state.StripLinkTracking, Translator.Business_Managed_StripLinkTracking),
            When(state.AttachmentSafety, Translator.Business_Managed_AttachmentSafety),
            When(state.BlockExecutableAttachments, Translator.Business_Policy_ExecutableAttachments),
            When(state.ShowSenderAddress, Translator.Business_Managed_ShowSenderAddress),
            When(state.BlockReadReceipts, Translator.Business_Policy_ReadReceipts));
        NotificationsManagedText = Lines(
            When(state.HideNotificationContent, Translator.Business_Managed_HideNotificationContent),
            When(state.BlockPushRelay, Translator.Business_Policy_PushRelay));
        AccountsManagedText = Lines(When(state.RestrictAccountDomains, AccountDomainsPolicyText));
        BackupManagedText = Lines(When(state.BlockCloudBackup, Translator.Business_Policy_BackupBlocked));
        SignatureManagedText = Lines(When(state.SignatureIsDefault, Translator.Business_Managed_DefaultSignature));
        MessageListManagedText = Lines(When(state.BlockSenderPictureLookups, Translator.Business_Policy_SenderPictures));
        OutgoingManagedText = Lines(
            When(state.ConfirmExternalRecipients, Translator.Business_Managed_ExternalRecipients),
            When(state.ConfirmLargeSends, Translator.Business_Managed_LargeSends),
            When(state.RequireUndoSend, Translator.Business_Managed_UndoSend),
            When(state.Footer is not null, FooterScopeText));
        IncomingManagedText = Lines(
            When(state.SafetyTips, Translator.Business_Managed_SafetyTips),
            When(state.TagExternalSenders, Translator.Business_Managed_ExternalSenders),
            When(state.FlaggedSenders.Count > 0, state.FlaggedSenders.Count == 1 ? Translator.Business_Policy_FlaggedSendersOne : string.Format(Translator.Business_Policy_FlaggedSenders, state.FlaggedSenders.Count)));
        DirectoryManagedText = Lines(When(state.DirectoryEnabled, DirectoryPolicyText));

        PolicyGroupsText = state.PolicyGroupNames.Count > 0
            ? string.Format(Translator.Business_PolicyGroups, string.Join(", ", state.PolicyGroupNames))
            : string.Empty;

        LastPolicyChangeText = _organizationService.LastPolicyChange is { } change
            && OrganizationPolicyNames.Describe(change, int.MaxValue) is { Length: > 0 } described
                ? string.Format(Translator.Business_PolicyChanged_Last, (change.ChangedUtc ?? DateTimeOffset.Now).ToLocalTime().ToString("t", CultureInfo.CurrentCulture), described)
                : string.Empty;

        // "Not provided" describes the member's own choice, not a managed setting.
        HasNothingManaged = !(state.IsAiDisabled || state.ProvidesIntelligence || HasAppLockManaged || HasPrivacyManaged || HasNotificationsManaged
            || HasAccountsManaged || HasBackupManaged || HasSignatureManaged || HasMessageListManaged
            || HasOutgoingManaged || HasIncomingManaged || HasDirectoryManaged);
    }

    /// <summary>
    /// Shows the last device report as sent, and the status the website computes from it: app lock missing while
    /// required, or mail accounts outside the allowed domains while they are restricted.
    /// </summary>
    private void ApplyDevice(OrganizationState state)
    {
        var refreshed = _organizationService.LastRefreshedUtc;
        HasLastChecked = state.IsMember && refreshed is not null;
        LastCheckedText = refreshed is { } checkedUtc
            ? string.Format(Translator.Business_LastChecked, checkedUtc.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture))
            : string.Empty;

        HasDeviceCompliance = state.IsActive && state.HasFeature(OrganizationFeatures.DeviceCompliance);
        if (!HasDeviceCompliance)
        {
            DeviceSummaryText = DeviceReportedText = DeviceStatusText = string.Empty;
            IsDeviceAttention = false;
            return;
        }

        var status = _organizationService.DeviceStatus;
        if (status is null)
        {
            DeviceSummaryText = string.Empty;
            DeviceReportedText = string.Format(Translator.Business_Device_NotReported, state.OrganizationName);
        }
        else
        {
            var appLock = status.AppLock switch
            {
                OrganizationDeviceAppLock.Enabled => Translator.Business_Device_AppLockSet,
                OrganizationDeviceAppLock.NotSet => Translator.Business_Device_AppLockNotSet,
                _ => Translator.Business_Device_AppLockUnsupported
            };
            var platform = string.IsNullOrEmpty(status.Platform) ? status.Platform : char.ToUpperInvariant(status.Platform[0]) + status.Platform[1..];
            DeviceSummaryText = state.RestrictAccountDomains
                ? string.Format(Translator.Business_Device_Summary, platform, status.AppVersion, appLock,
                    string.Format(Translator.Business_Device_OutsideAccounts, status.DisallowedAccountCount))
                : string.Format(Translator.Business_Device_SummaryShort, platform, status.AppVersion, appLock);
            DeviceReportedText = string.Format(Translator.Business_Device_Reported, state.OrganizationName,
                status.ReportedUtc.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture));
        }

        var appLockMissing = state.RequireAppLock && _appLockService is { IsSupported: true, IsEnabled: false };
        var outsideAccounts = state.RestrictAccountDomains && _disallowedAccountCount > 0;
        IsDeviceAttention = appLockMissing || outsideAccounts;
        DeviceStatusText = appLockMissing ? string.Format(Translator.Business_Device_AttentionAppLock, state.OrganizationName)
            : outsideAccounts ? string.Format(Translator.Business_Device_AttentionAccounts, state.OrganizationName)
            : Translator.Business_Device_Ok;
    }

    /// <summary>
    /// A Team pays for seats. A Business has no seats: the summary sends its enabled members, and its account limit as the
    /// seat count, or the same number without a limit. An organization exactly at its limit therefore reads as having none.
    /// </summary>
    private static string GetSeatText(OrganizationState state)
    {
        if (state.Organization is not { } organization)
            return string.Empty;

        if (state.IsTeam)
            return string.Format(Translator.Business_SeatsValue, organization.SeatsUsed, organization.SeatCount);

        return organization.SeatCount > organization.SeatsUsed
            ? string.Format(Translator.Business_ActiveAccountsOfLimit, organization.SeatsUsed, organization.SeatCount)
            : string.Format(Translator.Business_ActiveAccountsValue, organization.SeatsUsed);
    }

    private void Apply(OrganizationState state)
    {
        _state = state;
        IsSignedIn = state.WinoAccountId is not null && !_isSessionExpired;
        IsSessionExpired = _isSessionExpired && state.WinoAccountId is not null;

        HasOrganization = state.IsMember;
        IsAdmin = state.IsAdmin;
        OrganizationName = state.OrganizationName;
        RoleText = state.Role switch
        {
            OrganizationRoles.Owner => Translator.Business_Role_Owner,
            OrganizationRoles.Admin => Translator.Business_Role_Admin,
            OrganizationRoles.Member => Translator.Business_Role_Member,
            _ => string.Empty
        };
        SeatHeaderText = state.IsTeam ? Translator.Business_SeatsHeader : Translator.Business_AccountsHeader;
        SeatText = GetSeatText(state);
        ManagedByText = !state.IsMember
            ? string.Empty
            : string.Format(state.IsAdmin ? Translator.Business_AdminManages : Translator.Business_ManagedBy, state.OrganizationName);
        HasAccessDisabled = state.IsAccessDisabled;
        AccessDisabledText = HasAccessDisabled ? string.Format(Translator.Business_AccessDisabled, state.OrganizationName) : string.Empty;
        IsInactive = state.IsMember && !state.IsActive && !state.IsAccessDisabled;
        IsBusinessIdentity = state.IsBusinessIdentity;
        OnPropertyChanged(nameof(ShowsPlanOffers));
        AdminVisibilityText = state.HasFeature(OrganizationFeatures.DeviceCompliance)
            ? Translator.Business_AdminVisibility
            : Translator.Business_AdminVisibilityTeam;
        HasOverdueInvoice = state.OverdueInvoice is not null;
        OverdueInvoiceText = OrganizationBillingTexts.OverdueMessage(state);
        OverdueInvoiceActionText = HasOverdueInvoice ? OrganizationBillingTexts.OverdueAction(state) : string.Empty;

        AiPolicyText = !state.IsAiDisabled
            ? state.ProvidesIntelligence
                ? OrganizationIntelligenceTexts.ProvidedBy(state.OrganizationName)
                : Translator.Business_Policy_AiNotProvided
            : state.IsAiDisabledByGroup ? Translator.Business_Policy_AiOffGroup
            : string.Format(Translator.Business_Policy_AiOffBy, state.OrganizationName);
        HasCompanySignature = state.CompanySignatureHtml is not null;

        var announcement = state.Announcement;
        HasAnnouncement = announcement is not null;
        AnnouncementText = announcement?.Text ?? string.Empty;
        HasAnnouncementLink = Uri.TryCreate(announcement?.Url, UriKind.Absolute, out _);

        var support = state.Support;
        SupportEmail = support?.Email?.Trim() ?? string.Empty;
        SupportPhone = support?.Phone?.Trim() ?? string.Empty;
        HasSupportEmail = SupportEmail.Length > 0;
        HasSupportPhone = SupportPhone.Length > 0;
        HasSupportLink = Uri.TryCreate(support?.Url, UriKind.Absolute, out _);
        HasSupportContact = HasSupportEmail || HasSupportPhone || HasSupportLink;
        HasReportAddress = state.ReportAddress is not null;
        ReportAddressText = HasReportAddress ? string.Format(Translator.Business_Support_ReportAddress, state.ReportAddress) : string.Empty;
        HasReportsCard = state.IsReportPortalOn;
        ReportsDescription = HasReportsCard ? string.Format(Translator.Business_Reports_Description, state.OrganizationName) : string.Empty;
        HasPracticeNotice = state.PracticeNotice;
        PracticeNoticeText = HasPracticeNotice ? string.Format(Translator.Business_Practice_Notice, state.OrganizationName) : string.Empty;
        SupportDescription = HasSupportContact ? string.Format(Translator.Business_Support_Description, state.OrganizationName) : string.Empty;

        AccountDomainsPolicyText = state.RestrictAccountDomains
            ? string.Format(Translator.Business_Policy_AccountDomainsRestricted, string.Join(", ", state.AllowedAccountDomains))
            : Translator.Business_Policy_AccountDomainsNotManaged;
        if (!state.RestrictAccountDomains)
            ApplyDisallowedAccounts(state, 0);

        BackupPolicyText = state.BlockCloudBackup ? Translator.Business_Policy_BackupBlocked : Translator.Business_Policy_BackupNotManaged;
        DirectoryPolicyText = state.DirectoryEnabled
            ? (_directory?.Count ?? 0) == 1 ? Translator.Business_Policy_DirectoryOnPeopleOne : string.Format(Translator.Business_Policy_DirectoryOnPeople, _directory?.Count ?? 0)
            : Translator.Business_Policy_DirectoryOff;

        var joinable = state.Joinable is { OrganizationName: { } joinableName } offer && !string.IsNullOrWhiteSpace(joinableName) ? offer : null;
        HasJoinOffer = joinable is not null;
        JoinOfferTitle = joinable is not null ? string.Format(Translator.Business_Join_Title, joinable.OrganizationName) : string.Empty;
        var isJoinPending = joinable?.RequestStatus == OrganizationJoinRequestStatuses.Pending;
        JoinOfferText = joinable is null ? string.Empty
            : isJoinPending ? string.Format(Translator.Business_Join_Pending, joinable.OrganizationName)
            : joinable.IsFull ? Translator.BusinessSignIn_Full
            : joinable.Mode == OrganizationJoinModes.Auto ? string.Format(Translator.Business_Join_Auto, joinable.Domain)
            : string.Format(Translator.Business_Join_Request, joinable.Domain);
        JoinOfferButtonText = isJoinPending ? Translator.Business_Join_ViewRequest
            : joinable?.Mode == OrganizationJoinModes.Auto ? Translator.Business_Join_Open
            : Translator.Business_Join_AskOpen;

        HasPendingInvites = state.PendingInviteCount > 0;
        PendingInvitesText = state.PendingInviteCount switch
        {
            0 => string.Empty,
            1 => string.Format(Translator.Business_PendingInvitesOne, state.PendingInvites[0].OrganizationName),
            var count => string.Format(Translator.Business_PendingInvites, count),
        };
        NoOrganizationDescription = state.IsBusinessIdentity ? Translator.BusinessSignIn_None : Translator.Business_NoOrganizationDescription;
        var footer = state.Footer;
        HasFooter = footer is not null;
        FooterText = footer?.Text?.Trim() ?? string.Empty;
        FooterScopeText = footer is null ? string.Empty
            : string.Format(footer.Scope == OrganizationFooterScopes.External ? Translator.Business_Footer_External : Translator.Business_Footer_All, state.OrganizationName);

        var groupName = state.SignatureGroupName;
        HasSignatureGroup = !string.IsNullOrWhiteSpace(groupName);
        SignatureGroupText = HasSignatureGroup ? string.Format(Translator.Business_SignatureGroup, groupName) : string.Empty;

        ApplyGetStarted(state);
        ApplyOffboarding();
        ApplyManagedAreas(state);
        ApplyDevice(state);
        OnPropertyChanged(nameof(HasNoCompanySignature));
    }
}
