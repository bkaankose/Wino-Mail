using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Diagnostics;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Helpers;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Misc;
using Wino.Core.Services;
using Wino.Mail.ViewModels.Data;
using Wino.Core.Domain.Messaging.Client.Calendar;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Server;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.AccountSettings;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class AccountDetailsPageViewModel : MailBaseViewModel, IRecipient<WinoIntelligenceEntitlementChanged>
{
    private readonly IMailDialogService _dialogService;
    private readonly IAccountService _accountService;
    private readonly IFolderService _folderService;
    private readonly ICalendarService _calendarService;
    private readonly IStatePersistanceService _statePersistanceService;
    private readonly INewThemeService _themeService;
    private readonly IMailServerTestService _mailServerTestService;
    private readonly INotificationBuilder _notificationBuilder;
    private readonly IApplicationConfiguration _applicationConfiguration;
    private readonly IApplicationResourceResolver _resourceResolver;
    private readonly IFileService _fileService;
    private readonly IPreferencesService _preferencesService;
    private readonly IPictureStorageService _accountProfilePictureFileService;
    private readonly IWinoLogger _winoLogger;
    private readonly IAccountCapabilityService _accountCapabilityService;
    private readonly IMailProviderRegistry _providers;
    private readonly ISynchronizationManager _synchronizationManager;
    private readonly IWinoAccountIntelligenceSnapshotService? _entitlementService;
    private readonly IExchangeConnectionTester? _exchangeConnectionTester;
    private readonly IAccountReauthenticationService? _reauthenticationService;
    private readonly IExchangeInteractiveSignInService? _exchangeSignInService;
    private bool isLoaded = false;
    private readonly object _preferenceWriteGate = new();
    private Task _preferenceWrites = Task.CompletedTask;
    public bool HasPendingPreferenceWrites { get { lock (_preferenceWriteGate) return !_preferenceWrites.IsCompleted; } }
    public Task DrainPreferenceWritesAsync() { lock (_preferenceWriteGate) return _preferenceWrites; }

    [ObservableProperty]
    public partial MailAccount Account { get; set; }

    [ObservableProperty]
    public partial bool CanAccessWinoIntelligence { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeProfilePictureCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveProfilePictureCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshProfilePictureCommand))]
    public partial bool IsProfilePictureBusy { get; set; }

    public bool HasProfilePicture => Account?.ProfilePictureFileId.HasValue == true;
    public bool CanRefreshProfilePicture => Account != null && _providers.GetTraits(Account).SupportsProfileInfoSync;
    public string ProfilePictureDescription => CanRefreshProfilePicture
        ? Translator.AccountDetailsPage_ProfilePictureDescription
        : Translator.AccountDetailsPage_ProfilePictureChooseDescription;
    public string DeleteAccountDescription => Account?.IsLocalOnly == true
        ? Translator.SettingsDeleteAccount_LocalDescription
        : Translator.SettingsDeleteAccount_Description;
    public bool IsCalendarSynchronizationConfigurable => Account?.HasRemoteCalendarSource() == true;
    public ObservableCollection<IMailItemFolder> CurrentFolders { get; set; } = [];
    public ObservableCollection<AccountCalendar> AccountCalendars { get; set; } = [];
    public ObservableCollection<AccountCalendarSettingsItemViewModel> AccountCalendarSettingsItems { get; } = [];
    public ObservableCollection<AccountCalendarShowAsOption> ShowAsOptions { get; } = [];

    [ObservableProperty]
    public partial AccountCalendar SelectedPrimaryCalendar { get; set; }

    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; } = (int)AccountDetailsTab.General;

    [ObservableProperty]
    public partial string AccountName { get; set; }

    [ObservableProperty]
    public partial string SenderName { get; set; }

    [ObservableProperty]
    public partial AppColorViewModel SelectedColor { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsImapServer))]
    [NotifyPropertyChangedFor(nameof(IsExchangeModernAuth))]
    [NotifyPropertyChangedFor(nameof(IsExchangePasswordAuth))]
    [NotifyPropertyChangedFor(nameof(ExchangeServerDescription))]
    public partial CustomServerInformation ServerInformation { get; set; }

    [ObservableProperty]
    public partial List<AppColorViewModel> AvailableColors { get; set; }

    [ObservableProperty]
    public partial int SelectedIncomingServerConnectionSecurityIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedIncomingServerAuthenticationMethodIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedOutgoingServerConnectionSecurityIndex { get; set; }

    [ObservableProperty]
    public partial int SelectedOutgoingServerAuthenticationMethodIndex { get; set; }

    // Mail-related properties
    [ObservableProperty]
    public partial bool IsFocusedInboxEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsSignatureEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsAppendMessageSettingVisible { get; set; }

    [ObservableProperty]
    public partial bool IsAppendMessageSettinEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsJumpListEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsNotificationContentHidden { get; set; }

    [ObservableProperty]
    public partial bool IsProtocolLogEnabled { get; set; }

    [ObservableProperty]
    public partial AccountCapabilityOption SelectedCapabilityOption { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCapabilitiesCommand))]
    [NotifyPropertyChangedFor(nameof(IsCapabilitySelectionChanged))]
    [NotifyPropertyChangedFor(nameof(IsCapabilityReauthenticationNoticeVisible))]
    public partial bool IsMailCapabilitySelected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCapabilitiesCommand))]
    [NotifyPropertyChangedFor(nameof(IsCapabilitySelectionChanged))]
    [NotifyPropertyChangedFor(nameof(IsCapabilityReauthenticationNoticeVisible))]
    public partial bool IsCalendarCapabilitySelected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCapabilitiesCommand))]
    [NotifyPropertyChangedFor(nameof(IsCapabilitySelectionChanged))]
    [NotifyPropertyChangedFor(nameof(IsCapabilityReauthenticationNoticeVisible))]
    public partial bool IsContactsCapabilitySelected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCapabilitiesCommand))]
    [NotifyPropertyChangedFor(nameof(IsCapabilitySelectionChanged))]
    [NotifyPropertyChangedFor(nameof(IsCapabilityReauthenticationNoticeVisible))]
    public partial bool IsTasksCapabilitySelected { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCapabilitiesCommand))]
    public partial bool IsApplyingCapabilities { get; set; }

    public bool IsFocusedInboxSupportedForAccount => Account != null && Account.Preferences.IsFocusedInboxEnabled != null;
    public bool IsImapServer => ServerInformation != null && Account is { ProviderType: not MailProviderType.Exchange, IsLocalOnly: false };
    public bool HasMailAccess => Account?.IsMailAccessGranted == true;
    public bool HasCalendarAccess => Account?.IsCalendarAccessGranted == true;
    public bool HasContactAccess => Account?.IsContactAccessGranted == true;
    public bool HasTaskAccess => Account?.IsTaskAccessGranted == true;
    public bool IsTaskReauthorizationRequired => Account?.IsTaskReauthorizationRequired == true;
    public bool IsContactReauthorizationRequired => Account?.IsContactReauthorizationRequired == true;
    public bool IsOAuthCapabilityEditable => Account != null && _providers.GetTraits(Account.ProviderType).UsesInteractiveOAuth;
    public bool IsSharedMailboxesEntryVisible => Account != null && _providers.GetTraits(Account).SupportsSharedMailboxes;
    public bool IsCapabilitySelectionChanged => Account is not null &&
        (Account.IsMailAccessGranted != IsMailCapabilitySelected ||
         Account.IsCalendarAccessGranted != IsCalendarCapabilitySelected ||
         Account.IsContactAccessEnabled != IsContactsCapabilitySelected ||
         Account.IsTaskAccessEnabled != IsTasksCapabilitySelected);

    /// <summary>
    /// Gets whether the sender display name is worth showing for this account.
    /// <para>
    /// Only IMAP accounts build their own From header locally, so only there does this value reach
    /// the recipient. Outlook has Exchange stamp the mailbox's directory display name over it, and
    /// Gmail's alias sync always supplies a per-alias sender name that takes precedence. On both,
    /// the value is additionally overwritten by the next provider profile sync, so the field is
    /// hidden rather than shown as read-only. Per-alias sender names remain editable under Aliases.
    /// </para>
    /// </summary>
    public bool IsSenderNameEditable => Account?.ProviderType is MailProviderType.IMAP4 or MailProviderType.POP3;
    public bool IsPop3Account => Account?.ProviderType == MailProviderType.POP3;
    public string ServerSettingsTitle => IsPop3Account ? Translator.SettingsEditAccountDetails_Pop3Settings_Title : Translator.SettingsEditAccountDetails_ImapCalDavSettings_Title;
    public string ServerSettingsDescription => IsPop3Account ? Translator.SettingsEditAccountDetails_Pop3Settings_Description : Translator.SettingsEditAccountDetails_ImapCalDavSettings_Description;

    public string ContactIntegrationSourceText => GetIntegrationSourceText(Account?.ContactIntegrationSource);
    public string TaskIntegrationSourceText => GetIntegrationSourceText(Account?.TaskIntegrationSource);

    private static string GetIntegrationSourceText(AccountIntegrationSource? source)
        => source == AccountIntegrationSource.Local
            ? Translator.AccountDetailsPage_IntegrationSourceLocal
            : Translator.AccountDetailsPage_IntegrationSourceProvider;
    public string ProviderIconPath => _resourceResolver.ResolvePackagedResource(
        Account?.SpecialImapProvider != SpecialImapProvider.None
            ? $"Assets/Providers/{Account?.SpecialImapProvider}.png"
            : $"Assets/Providers/{Account?.ProviderType}.png").ToString();
    public string Address => Account?.Address ?? string.Empty;
    public bool IsInitialSynchronizationSummaryVisible => Account?.CreatedAt.HasValue == true
                                                          && Account.InitialSynchronizationRange != InitialSynchronizationRange.Everything
                                                          && _providers.GetTraits(Account.ProviderType).AppliesMailSynchronizationRange;

    public MailSynchronizationRangeSettingViewModel SyncRange { get; }
    public string InitialSynchronizationSummary => Account?.CreatedAt is not DateTime createdAtUtc
        ? string.Empty
        : Account.InitialSynchronizationRange.ToCutoffDateUtc(createdAtUtc) is not DateTime cutoffDateUtc
            ? string.Empty
            : string.Format(
            Translator.AccountDetailsPage_InitialSynchronization_Description,
            cutoffDateUtc.ToLocalTime().ToString("D", CultureInfo.CurrentUICulture));

    public ObservableCollection<ImapAuthenticationMethodModel> AvailableAuthenticationMethods { get; } =
    [
        new ImapAuthenticationMethodModel(Core.Domain.Enums.ImapAuthenticationMethod.Auto, Translator.ImapAuthenticationMethod_Auto),
        new ImapAuthenticationMethodModel(Core.Domain.Enums.ImapAuthenticationMethod.None, Translator.ImapAuthenticationMethod_None),
        new ImapAuthenticationMethodModel(Core.Domain.Enums.ImapAuthenticationMethod.NormalPassword, Translator.ImapAuthenticationMethod_Plain),
        new ImapAuthenticationMethodModel(Core.Domain.Enums.ImapAuthenticationMethod.Ntlm, Translator.ImapAuthenticationMethod_Ntlm),
        new ImapAuthenticationMethodModel(Core.Domain.Enums.ImapAuthenticationMethod.CramMd5, Translator.ImapAuthenticationMethod_CramMD5),
        new ImapAuthenticationMethodModel(Core.Domain.Enums.ImapAuthenticationMethod.DigestMd5, Translator.ImapAuthenticationMethod_DigestMD5)
    ];

    public List<ImapConnectionSecurityModel> AvailableConnectionSecurities { get; set; } =
    [
        new ImapConnectionSecurityModel(Core.Domain.Enums.ImapConnectionSecurity.Auto, Translator.ImapConnectionSecurity_Auto),
        new ImapConnectionSecurityModel(Core.Domain.Enums.ImapConnectionSecurity.SslTls, Translator.ImapConnectionSecurity_SslTls),
        new ImapConnectionSecurityModel(Core.Domain.Enums.ImapConnectionSecurity.StartTls, Translator.ImapConnectionSecurity_StartTls),
        new ImapConnectionSecurityModel(Core.Domain.Enums.ImapConnectionSecurity.None, Translator.ImapConnectionSecurity_None)
    ];

    public List<AccountCapabilityOption> CapabilityOptions { get; } =
    [
        new(true, false, Translator.AccountCapability_MailOnly),
        new(false, true, Translator.AccountCapability_CalendarOnly),
        new(true, true, Translator.AccountCapability_MailAndCalendar)
    ];


    public AccountDetailsPageViewModel(IMessenger messenger, IMailDialogService dialogService,
        IAccountService accountService,
        IFolderService folderService,
        ICalendarService calendarService,
        IStatePersistanceService statePersistanceService,
        INewThemeService themeService,
        IMailServerTestService mailServerTestService,
        INotificationBuilder notificationBuilder,
        IApplicationConfiguration applicationConfiguration,
        IApplicationResourceResolver resourceResolver,
        IFileService fileService,
        IPictureStorageService accountProfilePictureFileService,
        IPreferencesService preferencesService,
        IWinoLogger winoLogger,
        IAccountCapabilityService accountCapabilityService,
        ISynchronizationManager synchronizationManager,
        IMailProviderRegistry providers,
        IMailSynchronizationRangeService rangeService,
        IWinoAccountIntelligenceSnapshotService? entitlementService = null,
        IExchangeConnectionTester? exchangeConnectionTester = null,
        IAccountReauthenticationService? reauthenticationService = null,
        IExchangeInteractiveSignInService? exchangeSignInService = null,
        IAutomaticReplyService? automaticReplyService = null,
        IAdditionalCalendarService? additionalCalendarService = null) : base(messenger)
    {
        _additionalCalendars = additionalCalendarService;
        _automaticReplies = automaticReplyService;
        _exchangeSignInService = exchangeSignInService;
        _dialogService = dialogService;
        _accountService = accountService;
        _folderService = folderService;
        _calendarService = calendarService;
        _statePersistanceService = statePersistanceService;
        _themeService = themeService;
        _mailServerTestService = mailServerTestService;
        _notificationBuilder = notificationBuilder;
        _applicationConfiguration = applicationConfiguration;
        _resourceResolver = resourceResolver;
        _fileService = fileService;
        _accountProfilePictureFileService = accountProfilePictureFileService;
        _preferencesService = preferencesService;
        _winoLogger = winoLogger;
        _accountCapabilityService = accountCapabilityService;
        _synchronizationManager = synchronizationManager;
        _providers = providers;
        _entitlementService = entitlementService;
        _exchangeConnectionTester = exchangeConnectionTester;
        _reauthenticationService = reauthenticationService;
        CanAccessWinoIntelligence = entitlementService?.CurrentEntitlement.CanAccessSurfaces == true;
        SyncRange = new MailSynchronizationRangeSettingViewModel(messenger, rangeService, ExecuteUIThread);

        var colorHexList = _themeService.GetAvailableAccountColors();
        AvailableColors = colorHexList.Select(a => new AppColorViewModel(a)).ToList();

        ShowAsOptions.Add(new AccountCalendarShowAsOption(CalendarItemShowAs.Free, Translator.CalendarShowAs_Free));
        ShowAsOptions.Add(new AccountCalendarShowAsOption(CalendarItemShowAs.Tentative, Translator.CalendarShowAs_Tentative));
        ShowAsOptions.Add(new AccountCalendarShowAsOption(CalendarItemShowAs.Busy, Translator.CalendarShowAs_Busy));
        ShowAsOptions.Add(new AccountCalendarShowAsOption(CalendarItemShowAs.OutOfOffice, Translator.CalendarShowAs_OutOfOffice));
        ShowAsOptions.Add(new AccountCalendarShowAsOption(CalendarItemShowAs.WorkingElsewhere, Translator.CalendarShowAs_WorkingElsewhere));
    }

    [RelayCommand]
    private Task SetupSpecialFolders()
        => _dialogService.HandleSystemFolderConfigurationDialogAsync(Account.Id, _folderService);

    [RelayCommand]
    private void EditSignature()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.SettingsSignature_Title, WinoPage.SignatureManagementPage, Account.Id));

    [RelayCommand]
    private void ManageMailFilters()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.MailFilters_Title, WinoPage.MailFiltersPage, Account.Id));

    [RelayCommand]
    private void EditAliases()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.SettingsManageAliases_Title, WinoPage.AliasManagementPage, Account.Id));

    [RelayCommand]
    private void ManageSharedMailboxes()
    {
        if (IsSharedMailboxesEntryVisible)
            Messenger.Send(new BreadcrumbNavigationRequested(Translator.SharedMailboxes_Title, WinoPage.SharedMailboxesPage, Account.Id));
    }

    [RelayCommand]
    private void EditCategories()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.MailCategoryManagementPage_Title, WinoPage.MailCategoryManagementPage, Account.Id));

    [RelayCommand]
    private void CustomizeFolderList()
        => Messenger.Send(new BreadcrumbNavigationRequested(Translator.FolderCustomization_Title, WinoPage.FolderCustomizationPage, Account.Id));

    [RelayCommand]
    private void ConfigureUnreadBadges()
        => Messenger.Send(new BreadcrumbNavigationRequested(
            string.Format(Translator.UnreadBadges_AccountSettingsTitleFormat, Account.Name),
            WinoPage.AccountUnreadBadgePage,
            Account.Id));

    [RelayCommand]
    private void ManageWinoIntelligence()
    {
        if (CanAccessWinoIntelligence)
            Messenger.Send(new BreadcrumbNavigationRequested(Translator.SemanticIndex_PageTitle, WinoPage.WinoIntelligenceManagementPage, Account.Id));
    }

    public void Receive(WinoIntelligenceEntitlementChanged message)
        => _ = ExecuteUIThread(() => CanAccessWinoIntelligence = message.Entitlement.CanAccessSurfaces);

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<WinoIntelligenceEntitlementChanged>(this);
        Messenger.Register<AutomaticReplyStateChanged>(this);
        Messenger.Register<CalendarListAdded>(this);
        Messenger.Register<CalendarListDeleted>(this);
        SyncRange.RegisterRecipients();
        if (_entitlementService is not null)
            _ = RefreshEntitlementAsync();
    }

    protected override void UnregisterRecipients()
    {
        Messenger.Unregister<WinoIntelligenceEntitlementChanged>(this);
        Messenger.Unregister<AutomaticReplyStateChanged>(this);
        Messenger.Unregister<CalendarListAdded>(this);
        Messenger.Unregister<CalendarListDeleted>(this);
        SyncRange.UnregisterRecipients();
        base.UnregisterRecipients();
    }

    private async Task RefreshEntitlementAsync()
    {
        var entitlement = await _entitlementService!.GetEntitlementAsync().ConfigureAwait(false);
        await ExecuteUIThread(() => CanAccessWinoIntelligence = entitlement.CanAccessSurfaces);
    }

    [RelayCommand]
    private void EditImapCalDavSettings()
        => Messenger.Send(new BreadcrumbNavigationRequested(
            Translator.ImapCalDavSettingsPage_TitleEdit,
            WinoPage.ImapCalDavSettingsPage,
            ImapCalDavSettingsNavigationContext.CreateForEditMode(Account.Id)));

    private bool CanApplyCapabilities() => Account is not null && IsCapabilitySelectionChanged && !IsApplyingCapabilities &&
        (IsMailCapabilitySelected || IsCalendarCapabilitySelected || IsContactsCapabilitySelected || IsTasksCapabilitySelected);

    [RelayCommand(CanExecute = nameof(CanApplyCapabilities))]
    private async Task ApplyCapabilitiesAsync()
    {
        if (!await ConfirmCapabilityTransitionsAsync())
        {
            IsMailCapabilitySelected = Account.IsMailAccessGranted;
            IsCalendarCapabilitySelected = Account.IsCalendarAccessGranted;
            IsContactsCapabilitySelected = Account.IsContactAccessEnabled;
            IsTasksCapabilitySelected = Account.IsTaskAccessEnabled;
            return;
        }

        var previousMail = Account.IsMailAccessGranted;
        var previousCalendar = Account.IsCalendarAccessGranted;
        IsApplyingCapabilities = true;
        try
        {
            Account = await _accountCapabilityService.ApplyAsync(
                Account,
                IsMailCapabilitySelected,
                IsCalendarCapabilitySelected,
                IsContactsCapabilitySelected,
                IsTasksCapabilitySelected);

            if (IsMailCapabilitySelected && !previousMail)
                await _synchronizationManager.SynchronizeFoldersAsync(Account.Id);
            if (IsCalendarCapabilitySelected && !previousCalendar)
                await _synchronizationManager.SynchronizeCalendarAsync(new CalendarSynchronizationOptions { AccountId = Account.Id, Type = CalendarSynchronizationType.CalendarMetadata });

            _dialogService.InfoBarMessage(Translator.EditAccountDetailsPage_SaveSuccess_Title, Translator.EditAccountDetailsPage_SaveSuccess_Message, InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            IsMailCapabilitySelected = Account.IsMailAccessGranted;
            IsCalendarCapabilitySelected = Account.IsCalendarAccessGranted;
            IsContactsCapabilitySelected = Account.IsContactAccessEnabled;
            IsTasksCapabilitySelected = Account.IsTaskAccessEnabled;
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            IsApplyingCapabilities = false;
        }
    }

    /// <summary>
    /// Asks once for every selected transition that removes data from this device. Turning a
    /// feature off deletes its local data, local stores included. Enabling contacts or tasks
    /// replaces any local store with the provider's.
    /// </summary>
    private async Task<bool> ConfirmCapabilityTransitionsAsync()
    {
        var titles = new List<string>();
        var messages = new List<string>();

        if (Account.IsMailAccessGranted && !IsMailCapabilitySelected)
        {
            titles.Add(Translator.AccountDetailsPage_MailTransitionTitle);
            messages.Add(Translator.AccountDetailsPage_DisableMailConfirmation_Device);
        }

        if (Account.IsCalendarAccessGranted && !IsCalendarCapabilitySelected)
        {
            titles.Add(Translator.AccountDetailsPage_CalendarTransitionTitle);
            messages.Add(Translator.AccountDetailsPage_DisableCalendarConfirmation_Device);
        }

        if (Account.IsContactAccessEnabled != IsContactsCapabilitySelected)
        {
            titles.Add(IsContactsCapabilitySelected
                ? Translator.AccountDetailsPage_ContactsTransitionTitle
                : Translator.AccountDetailsPage_DisableContactsTitle);
            messages.Add(IsContactsCapabilitySelected
                ? Translator.AccountDetailsPage_EnableContactsConfirmation
                : Translator.AccountDetailsPage_DisableContactsConfirmation);
        }

        if (Account.IsTaskAccessEnabled != IsTasksCapabilitySelected)
        {
            titles.Add(IsTasksCapabilitySelected
                ? Translator.AccountDetailsPage_TasksTransitionTitle
                : Translator.AccountDetailsPage_DisableTasksTitle);
            messages.Add(IsTasksCapabilitySelected
                ? Translator.AccountDetailsPage_EnableTasksConfirmation
                : Translator.AccountDetailsPage_DisableTasksConfirmation);
        }

        if (messages.Count == 0)
            return true;

        var title = titles.Count == 1 ? titles[0] : Translator.AccountDetailsPage_CapabilityTransitionTitle;

        return await _dialogService.ShowConfirmationDialogAsync(
            string.Join(Environment.NewLine + Environment.NewLine, messages),
            title,
            Translator.Buttons_Apply);
    }

    [RelayCommand]
    private async Task ReauthorizeContactsAsync()
    {
        IsContactsCapabilitySelected = true;
        await ApplyCapabilitiesAsync();
        if (!Account.IsContactReauthorizationRequired)
            Messenger.Send(new NewContactSynchronizationRequested(new ContactSynchronizationOptions { AccountId = Account.Id, Type = ContactSynchronizationType.Delta }));
    }

    [RelayCommand]
    private async Task ReauthorizeTasksAsync()
    {
        IsTasksCapabilitySelected = true;
        await ApplyCapabilitiesAsync();

        if (Account.IsTaskReauthorizationRequired)
            return;

        await _synchronizationManager.SynchronizeTasksAsync(new TaskSynchronizationOptions
        {
            AccountId = Account.Id,
            Type = TaskSynchronizationType.Full,
            IsUserInitiated = true
        });
    }

    [RelayCommand]
    private async Task SaveChangesAsync()
    {
        await UpdateAccountAsync();

        _dialogService.InfoBarMessage(Translator.EditAccountDetailsPage_SaveSuccess_Title, Translator.EditAccountDetailsPage_SaveSuccess_Message, InfoBarMessageType.Success);
    }

    [RelayCommand]
    private async Task ExportProtocolLogsAsync()
    {
        if (Account == null)
            return;

        var logsFolder = WinoProtocolLogger.GetAccountLogFolder(
            _applicationConfiguration.ApplicationDataFolderPath,
            Account.Id);

        if (!System.IO.Directory.Exists(logsFolder))
        {
            _dialogService.InfoBarMessage(
                Translator.Info_LogsNotFoundTitle,
                Translator.ProtocolLog_NoLogsMessage,
                InfoBarMessageType.Error);
            return;
        }

        var selectedFolderPath = await _dialogService.PickFolderAsync();
        if (string.IsNullOrEmpty(selectedFolderPath))
            return;

        try
        {
            var archiveFileName = $"Wino-Protocol-{Account.Id:N}-{DateTime.Now:yyyyMMdd-HHmmss}.zip";
            var archivePath = await _fileService.CreateLogsArchiveAsync(
                logsFolder,
                selectedFolderPath,
                archiveFileName);

            if (string.IsNullOrEmpty(archivePath))
            {
                _dialogService.InfoBarMessage(
                    Translator.Info_LogsNotFoundTitle,
                    Translator.ProtocolLog_NoLogsMessage,
                    InfoBarMessageType.Error);
                return;
            }

            _dialogService.InfoBarMessage(
                Translator.ProtocolLog_ArchiveSavedTitle,
                string.Format(Translator.ProtocolLog_ArchiveSavedMessage, archiveFileName),
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                ex.Message,
                InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task UploadProtocolLogsAsync()
    {
        if (Account == null)
            return;

        var logsFolder = WinoProtocolLogger.GetAccountLogFolder(
            _applicationConfiguration.ApplicationDataFolderPath,
            Account.Id);

        if (!System.IO.Directory.Exists(logsFolder))
        {
            _dialogService.InfoBarMessage(
                Translator.Info_LogsNotFoundTitle,
                Translator.ProtocolLog_NoLogsMessage,
                InfoBarMessageType.Error);
            return;
        }

        var archiveFileName = $"Wino-Protocol-{Account.Id:N}.zip";
        var archivePath = await _fileService.CreateLogsArchiveAsync(
            logsFolder,
            _applicationConfiguration.ApplicationTempFolderPath,
            archiveFileName,
            sanitizeSensitiveData: true);

        if (string.IsNullOrEmpty(archivePath))
        {
            _dialogService.InfoBarMessage(
                Translator.Info_LogsNotFoundTitle,
                Translator.ProtocolLog_NoLogsMessage,
                InfoBarMessageType.Error);
            return;
        }

        try
        {
            await _winoLogger.UploadDiagnosticLogsAsync(archivePath, _preferencesService.DiagnosticId);
            _dialogService.InfoBarMessage(
                Translator.Info_LogsUploadedTitle,
                string.Format(Translator.Info_LogsUploadedMessage, archiveFileName),
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to upload IMAP protocol logs to Sentry.");
            _dialogService.InfoBarMessage(
                Translator.GeneralTitle_Error,
                Translator.Info_LogsUploadFailedMessage,
                InfoBarMessageType.Error);
        }
    }

    [RelayCommand]
    private async Task DeleteAccountAsync()
    {
        if (Account == null)
            return;

        var account = Account;

        // Question and title is reverted on purpose. We messed up the language translations for this one.
        var confirmation = await _dialogService.ShowConfirmationDialogAsync(
            account.IsLocalOnly
                ? Translator.DialogMessage_DeleteLocalAccountConfirmationTitle
                : account.ProviderType == MailProviderType.POP3
                    ? Translator.DialogMessage_DeletePop3AccountConfirmationTitle
                    : Translator.DialogMessage_DeleteAccountConfirmationTitle,
            string.Format(Translator.DialogMessage_DeleteAccountConfirmationMessage, account.Name),
            Translator.Buttons_Delete);

        if (!confirmation)
            return;

        await _synchronizationManager.DestroySynchronizerAsync(account.Id);
        await _accountService.DeleteAccountAsync(account);
        await _notificationBuilder.UpdateTaskbarIconBadgeAsync();

        _dialogService.InfoBarMessage(Translator.Info_AccountDeletedTitle, string.Format(Translator.Info_AccountDeletedMessage, account.Name), InfoBarMessageType.Success);

        Messenger.Send(new BackBreadcrumNavigationRequested());
    }

    [RelayCommand]
    private async Task ValidateImapSettingsAsync()
    {
        try
        {
            var candidate = BuildCorrectedConnectionCandidate();
            await ValidateConnectionCandidateAsync(candidate);
            _dialogService.InfoBarMessage(Translator.IMAPSetupDialog_ValidationSuccess_Title, Translator.IMAPSetupDialog_ValidationSuccess_Message, InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            if (ex is ImapValidationException { ProtocolLog.Length: > 0 } validationException)
            {
                await _dialogService.ShowImapValidationFailedDialogAsync(
                    validationException.Message,
                    validationException.ProtocolLog);
            }
            else
            {
                _dialogService.InfoBarMessage(Translator.IMAPSetupDialog_ValidationFailed_Title, ex.Message, InfoBarMessageType.Error);
            }
        }
    }

    [RelayCommand]
    private async Task UpdateCustomServerInformationAsync()
    {
        try
        {
            var candidate = BuildCorrectedConnectionCandidate();
            await ValidateConnectionCandidateAsync(candidate);

            Account.ServerInformation = candidate;
            Account.AttentionReason = AccountAttentionReason.None;
            await _accountService.UpdateImapConnectionSettingsAsync(Account, candidate);
            await _synchronizationManager.DestroySynchronizerAsync(Account.Id);
            ServerInformation = candidate;

            Messenger.Send(new NewMailSynchronizationRequested(new MailSynchronizationOptions
            {
                AccountId = Account.Id,
                Type = MailSynchronizationType.FullFolders
            }));

            _dialogService.InfoBarMessage(Translator.IMAPSetupDialog_SaveImapSuccess_Title, Translator.IMAPSetupDialog_SaveImapSuccess_Message, InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _dialogService.InfoBarMessage(Translator.IMAPSetupDialog_ValidationFailed_Title, ex.Message, InfoBarMessageType.Error);
        }
    }

    private bool CanChangeProfilePicture() => Account != null && !IsProfilePictureBusy;

    [RelayCommand(CanExecute = nameof(CanChangeProfilePicture))]
    private async Task ChangeProfilePictureAsync()
    {
        var imageData = await _dialogService.PickWindowsFileContentAsync(".jpg", ".jpeg", ".png", ".webp");
        if (imageData == null || imageData.Length == 0)
            return;

        IsProfilePictureBusy = true;

        try
        {
            var previousProfilePictureFileId = Account.ProfilePictureFileId;
            var newProfilePictureFileId = await _accountProfilePictureFileService.SavePictureAsync(PictureKind.AccountProfile, imageData);
            Account.ProfilePictureFileId = newProfilePictureFileId;
            Account.Base64ProfilePictureData = string.Empty;
            Account.IsProfilePictureBackfillComplete = true;

            try
            {
                await _accountService.UpdateAccountAsync(Account);
            }
            catch
            {
                await _accountProfilePictureFileService.DeletePictureAsync(PictureKind.AccountProfile, newProfilePictureFileId);
                Account.ProfilePictureFileId = previousProfilePictureFileId;
                throw;
            }

            if (previousProfilePictureFileId is { } obsoleteProfilePictureFileId)
                await _accountProfilePictureFileService.DeletePictureAsync(PictureKind.AccountProfile, obsoleteProfilePictureFileId);

            Account = await _accountService.GetAccountAsync(Account.Id);
            _dialogService.InfoBarMessage(
                Translator.AccountDetailsPage_ProfilePictureUpdatedTitle,
                Translator.AccountDetailsPage_ProfilePictureUpdatedMessage,
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _winoLogger.CaptureException(ex, "ChangeAccountProfilePicture");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            IsProfilePictureBusy = false;
        }
    }

    private bool CanRemoveProfilePicture() => HasProfilePicture && !IsProfilePictureBusy;

    [RelayCommand(CanExecute = nameof(CanRemoveProfilePicture))]
    private async Task RemoveProfilePictureAsync()
    {
        IsProfilePictureBusy = true;

        try
        {
            var previousProfilePictureFileId = Account.ProfilePictureFileId;
            Account.ProfilePictureFileId = null;
            Account.Base64ProfilePictureData = string.Empty;
            Account.IsProfilePictureBackfillComplete = true;
            await _accountService.UpdateAccountAsync(Account);

            if (previousProfilePictureFileId is { } obsoleteProfilePictureFileId)
                await _accountProfilePictureFileService.DeletePictureAsync(PictureKind.AccountProfile, obsoleteProfilePictureFileId);

            Account = await _accountService.GetAccountAsync(Account.Id);
            _dialogService.InfoBarMessage(
                Translator.AccountDetailsPage_ProfilePictureRemovedTitle,
                Translator.AccountDetailsPage_ProfilePictureRemovedMessage,
                InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _winoLogger.CaptureException(ex, "RemoveAccountProfilePicture");
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            IsProfilePictureBusy = false;
        }
    }

    private bool CanRefreshProfilePictureFromProvider() => CanRefreshProfilePicture && !IsProfilePictureBusy;

    [RelayCommand(CanExecute = nameof(CanRefreshProfilePictureFromProvider))]
    private async Task RefreshProfilePictureAsync()
    {
        IsProfilePictureBusy = true;

        try
        {
            var result = await _synchronizationManager.SynchronizeProfileAsync(Account.Id);
            if (result.ProfileInformation == null)
                throw result.Exception ?? new InvalidOperationException(Translator.AccountDetailsPage_ProfilePictureRefreshFailedMessage);

            await _accountService.UpdateProfileInformationAsync(
                Account.Id,
                result.ProfileInformation,
                removePictureWhenConfirmedAbsent: true);
            Account = await _accountService.GetAccountAsync(Account.Id);

            var isFailure = result.ProfileInformation.ProfilePicture?.Status == ProfilePictureFetchStatus.FetchFailed;
            _dialogService.InfoBarMessage(
                isFailure ? Translator.AccountDetailsPage_ProfilePictureRefreshFailedTitle : Translator.AccountDetailsPage_ProfilePictureUpdatedTitle,
                isFailure ? Translator.AccountDetailsPage_ProfilePictureRefreshFailedMessage : Translator.AccountDetailsPage_ProfilePictureUpdatedMessage,
                isFailure ? InfoBarMessageType.Error : InfoBarMessageType.Success);
        }
        catch (Exception ex)
        {
            _winoLogger.CaptureException(ex, "RefreshAccountProfilePicture");
            _dialogService.InfoBarMessage(
                Translator.AccountDetailsPage_ProfilePictureRefreshFailedTitle,
                Translator.AccountDetailsPage_ProfilePictureRefreshFailedMessage,
                InfoBarMessageType.Error);
        }
        finally
        {
            IsProfilePictureBusy = false;
        }
    }

    private CustomServerInformation BuildCorrectedConnectionCandidate()
    {
        if (ServerInformation == null)
            throw new InvalidOperationException(Translator.Exception_NullAssignedAccount);

        var incomingAuth = AvailableAuthenticationMethods[SelectedIncomingServerAuthenticationMethodIndex].ImapAuthenticationMethod;
        var outgoingAuth = AvailableAuthenticationMethods[SelectedOutgoingServerAuthenticationMethodIndex].ImapAuthenticationMethod;
        if (incomingAuth == ImapAuthenticationMethod.EncryptedPassword || outgoingAuth == ImapAuthenticationMethod.EncryptedPassword)
            throw new InvalidOperationException(Translator.IMAPSetupDialog_EncryptedPasswordPromotionBlocked);

        return new CustomServerInformation
        {
            Id = ServerInformation.Id,
            AccountId = Account.Id,
            Address = ServerInformation.Address,
            IncomingServer = ServerInformation.IncomingServer,
            IncomingServerPort = ServerInformation.IncomingServerPort,
            IncomingServerUsername = ServerInformation.IncomingServerUsername,
            IncomingServerPassword = ServerInformation.IncomingServerPassword,
            IncomingServerType = ServerInformation.IncomingServerType,
            IncomingAuthenticationMethod = incomingAuth,
            IncomingServerSocketOption = AvailableConnectionSecurities[SelectedIncomingServerConnectionSecurityIndex].ImapConnectionSecurity,
            OutgoingServer = ServerInformation.OutgoingServer,
            OutgoingServerPort = ServerInformation.OutgoingServerPort,
            OutgoingServerUsername = ServerInformation.OutgoingServerUsername,
            OutgoingServerPassword = ServerInformation.OutgoingServerPassword,
            OutgoingAuthenticationMethod = outgoingAuth,
            OutgoingServerSocketOption = AvailableConnectionSecurities[SelectedOutgoingServerConnectionSecurityIndex].ImapConnectionSecurity,
            ProxyServer = ServerInformation.ProxyServer,
            ProxyServerPort = ServerInformation.ProxyServerPort,
            MaxConcurrentClients = ServerInformation.MaxConcurrentClients,
            CalendarSupportMode = ServerInformation.CalendarSupportMode,
            CalDavServiceUrl = ServerInformation.CalDavServiceUrl,
            CalDavUsername = ServerInformation.CalDavUsername,
            CalDavPassword = ServerInformation.CalDavPassword,
            ConnectionPolicyVersion = ImapConnectionPolicyVersion.Corrected
        };
    }

    private async Task ValidateConnectionCandidateAsync(CustomServerInformation candidate)
    {
        while (true)
        {
            var result = await _synchronizationManager.TestImapConnectivityAsync(candidate);
            if (!result.IsCertificateUIRequired)
            {
                if (!result.IsSuccess)
                    throw new ImapValidationException(result.FailedReason ?? Translator.IMAPSetupDialog_ConnectionFailedMessage, result.ProtocolLog);
                return;
            }

            await ServerCertificateTrustFlow.AcceptAsync(
                result.CertificateFailure,
                result.FailedReason,
                candidate,
                Account.Id,
                _dialogService.ShowServerCertificateTrustDialogAsync);
        }
    }

    public Task FolderSyncToggledAsync(IMailItemFolder folderStructure, bool isEnabled)
        => _folderService.ChangeFolderSynchronizationStateAsync(folderStructure.Id, isEnabled);

    public async Task FolderJumpListToggledAsync(IMailItemFolder folderStructure, bool isEnabled)
    {
        await _folderService.ChangeFolderJumpListStateAsync(folderStructure.Id, isEnabled);
        folderStructure.IsJumpListEnabled = isEnabled;
        await _notificationBuilder.UpdateJumpListOptionsAsync();
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeAsync(mode, parameters);

    public async Task InitializeAsync(NavigationMode mode, object? parameters)
    {
        await DrainPreferenceWritesAsync();
        isLoaded = false;
        base.OnNavigatedTo(mode, parameters);

        var accountId = parameters switch
        {
            Guid id => id,
            AccountDetailsNavigationContext context => context.AccountId,
            _ => Guid.Empty
        };
        var requestedTab = parameters is AccountDetailsNavigationContext navigationContext
            ? navigationContext.SelectedTab
            : (AccountDetailsTab?)null;

        // Coming back from the server settings page must not open it again.
        var shouldOpenServerSettings = mode != NavigationMode.Back &&
                                       parameters is AccountDetailsNavigationContext { OpenServerSettings: true };

        if (accountId != Guid.Empty)
        {
            Account = await _accountService.GetAccountAsync(accountId);
            AccountName = Account.Name;
            SenderName = Account.SenderName;
            ServerInformation = Account.ServerInformation;
            LoadExchangeSettings(shouldOpenServerSettings);
            SelectedCapabilityOption = ResolveCapabilityOption(Account.IsMailAccessGranted, Account.IsCalendarAccessGranted);

            IsFocusedInboxEnabled = Account.Preferences.IsFocusedInboxEnabled.GetValueOrDefault();
            IsSignatureEnabled = Account.Preferences.IsSignatureEnabled;

            IsAppendMessageSettingVisible = Account.ProviderType == MailProviderType.IMAP4;
            IsAppendMessageSettinEnabled = Account.Preferences.ShouldAppendMessagesToSentFolder;
            IsJumpListEnabled = Account.Preferences.IsJumpListEnabled;
            IsNotificationContentHidden = Account.Preferences.HideNotificationContent;
            IsProtocolLogEnabled = Account.IsProtocolLogEnabled;

            if (!string.IsNullOrEmpty(Account.AccountColorHex))
            {
                SelectedColor = AvailableColors.FirstOrDefault(a => a.Hex == Account.AccountColorHex);
            }
            else
            {
                SelectedColor = null;
            }

            if (ServerInformation != null)
            {
                if (ServerInformation.ConnectionPolicyVersion == ImapConnectionPolicyVersion.Legacy &&
                    (ServerInformation.IncomingAuthenticationMethod == ImapAuthenticationMethod.EncryptedPassword ||
                     ServerInformation.OutgoingAuthenticationMethod == ImapAuthenticationMethod.EncryptedPassword))
                {
                    AvailableAuthenticationMethods.Insert(3, new ImapAuthenticationMethodModel(
                        ImapAuthenticationMethod.EncryptedPassword,
                        Translator.ImapAuthenticationMethod_EncryptedPassword));
                }

                // Without the entry an OAuth account would read as Auto and be saved back as a password account.
                if ((ServerInformation.IncomingAuthenticationMethod == ImapAuthenticationMethod.OAuth2 ||
                     ServerInformation.OutgoingAuthenticationMethod == ImapAuthenticationMethod.OAuth2) &&
                    AvailableAuthenticationMethods.All(item => item.ImapAuthenticationMethod != ImapAuthenticationMethod.OAuth2))
                {
                    AvailableAuthenticationMethods.Add(new ImapAuthenticationMethodModel(
                        ImapAuthenticationMethod.OAuth2,
                        Translator.ImapAuthenticationMethod_OAuth2));
                }

                SelectedIncomingServerAuthenticationMethodIndex = AvailableAuthenticationMethods
                    .Select((item, index) => (item, index))
                    .FirstOrDefault(pair => pair.item.ImapAuthenticationMethod == ServerInformation.IncomingAuthenticationMethod).index;
                SelectedIncomingServerConnectionSecurityIndex = AvailableConnectionSecurities.FindIndex(a => a.ImapConnectionSecurity == ServerInformation.IncomingServerSocketOption);
                SelectedOutgoingServerAuthenticationMethodIndex = AvailableAuthenticationMethods
                    .Select((item, index) => (item, index))
                    .FirstOrDefault(pair => pair.item.ImapAuthenticationMethod == ServerInformation.OutgoingAuthenticationMethod).index;
                SelectedOutgoingServerConnectionSecurityIndex = AvailableConnectionSecurities.FindIndex(a => a.ImapConnectionSecurity == ServerInformation.OutgoingServerSocketOption);
            }

            SelectedTabIndex = requestedTab.HasValue
                ? (int)requestedTab.Value
                : _statePersistanceService.ApplicationMode == WinoApplicationMode.Calendar && HasCalendarAccess
                    ? (int)AccountDetailsTab.Calendar
                    : HasMailAccess
                        ? (int)AccountDetailsTab.Mail
                        : (int)AccountDetailsTab.General;
            EnsureSelectedTabForCapabilities();

            if (shouldOpenServerSettings && IsImapServer)
            {
                await ExecuteUIThread(EditImapCalDavSettings);
            }

            var folderStructures = (await _folderService.GetFolderStructureForAccountAsync(Account.Id, false)).Folders;

            await ExecuteUIThread(() =>
            {
                CurrentFolders.Clear();

                foreach (var folder in folderStructures)
                {
                    CurrentFolders.Add(folder);
                }
            });

            // Load calendar list
            await LoadAccountCalendarsAsync();

            isLoaded = true;
        }
    }

    private async Task UpdateAccountAsync()
    {
        var protocolLogSettingChanged = Account.IsProtocolLogEnabled != IsProtocolLogEnabled;

        Account.Name = AccountName;
        Account.SenderName = SenderName;
        Account.AccountColorHex = SelectedColor?.Hex ?? string.Empty;
        Account.IsProtocolLogEnabled = IsProtocolLogEnabled;

        await _accountService.UpdateAccountAsync(Account);

        if (protocolLogSettingChanged)
        {
            // The MailKit protocol logger is selected when the account synchronizer and its pool
            // are constructed. Recreate it so the opt-in change takes effect immediately.
            await _synchronizationManager.DestroySynchronizerAsync(Account.Id);
        }
    }

    private async Task LoadAccountCalendarsAsync()
    {
        // TODO: This crashed.
        var calendars = await _calendarService.GetAccountCalendarsAsync(Account.Id);

        await ExecuteUIThread(() =>
        {
            AccountCalendars.Clear();
            AccountCalendarSettingsItems.Clear();

            foreach (var calendar in calendars)
            {
                if (!calendar.IsAdded)
                    AccountCalendars.Add(calendar);

                AccountCalendarSettingsItems.Add(new AccountCalendarSettingsItemViewModel(
                    calendar,
                    ShowAsOptions,
                    AvailableColors,
                    IsCalendarSynchronizationConfigurable && !calendar.IsAdded,
                    CalendarDefaultReminderOption.CreateOptions(_preferencesService.DefaultReminderDurationInSeconds, calendar.DefaultReminderInSeconds)));
            }

            SelectedPrimaryCalendar = AccountCalendars.FirstOrDefault(calendar => calendar.IsPrimary) ?? AccountCalendars.FirstOrDefault();
        });
    }

    public AccountCalendarShowAsOption GetShowAsOption(CalendarItemShowAs showAs)
        => ShowAsOptions.FirstOrDefault(option => option.ShowAs == showAs) ?? ShowAsOptions.First();

    public async Task UpdateCalendarSynchronizationAsync(AccountCalendar calendar, bool isEnabled)
    {
        if (calendar == null || calendar.IsSynchronizationEnabled == isEnabled)
            return;

        var previous = calendar.IsSynchronizationEnabled;
        calendar.IsSynchronizationEnabled = isEnabled;
        try { await _calendarService.UpdateAccountCalendarAsync(calendar); }
        catch { calendar.IsSynchronizationEnabled = previous; throw; }
    }

    public async Task UpdateCalendarDefaultShowAsAsync(AccountCalendar calendar, AccountCalendarShowAsOption option)
    {
        if (calendar == null || option == null || calendar.DefaultShowAs == option.ShowAs)
            return;

        var previous = calendar.DefaultShowAs;
        calendar.DefaultShowAs = option.ShowAs;
        try { await _calendarService.UpdateAccountCalendarAsync(calendar); }
        catch { calendar.DefaultShowAs = previous; throw; }
    }

    /// <summary>Stores the reminder new events in the calendar get. Kept in Wino only.</summary>
    public async Task UpdateCalendarDefaultReminderAsync(AccountCalendar calendar, CalendarDefaultReminderOption option)
    {
        if (calendar == null || option == null || calendar.DefaultReminderInSeconds == option.Seconds)
            return;

        var previous = calendar.DefaultReminderInSeconds;
        calendar.DefaultReminderInSeconds = option.Seconds;
        try { await _calendarService.UpdateAccountCalendarAsync(calendar); }
        catch { calendar.DefaultReminderInSeconds = previous; throw; }
    }

    public async Task UpdateCalendarColorAsync(AccountCalendarSettingsItemViewModel calendarItem, AppColorViewModel color)
    {
        if (calendarItem?.Calendar == null || color == null || calendarItem.Calendar.BackgroundColorHex == color.Hex)
            return;

        var previousColor = calendarItem.SelectedColor;
        var previousHex = calendarItem.Calendar.BackgroundColorHex;
        var previousOverride = calendarItem.Calendar.IsBackgroundColorUserOverridden;
        calendarItem.SetBackgroundColor(color);
        calendarItem.Calendar.IsBackgroundColorUserOverridden = true;
        try { await _calendarService.UpdateAccountCalendarAsync(calendarItem.Calendar); }
        catch
        {
            calendarItem.SetBackgroundColor(previousColor ?? new AppColorViewModel(previousHex));
            calendarItem.Calendar.BackgroundColorHex = previousHex;
            calendarItem.Calendar.IsBackgroundColorUserOverridden = previousOverride;
            throw;
        }
    }

    [RelayCommand]
    private void ResetColor()
        => SelectedColor = null;

    partial void OnSelectedColorChanged(AppColorViewModel oldValue, AppColorViewModel newValue)
    {
        if (Account != null)
        {
            _ = UpdateAccountAsync();
        }
    }

    partial void OnAccountChanged(MailAccount value)
    {
        SelectedCapabilityOption = value is null ? null! :
            ResolveCapabilityOption(value.IsMailAccessGranted, value.IsCalendarAccessGranted);
        OnPropertyChanged(nameof(IsFocusedInboxSupportedForAccount));
        OnPropertyChanged(nameof(ProviderIconPath));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(IsInitialSynchronizationSummaryVisible));
        OnPropertyChanged(nameof(InitialSynchronizationSummary));
        _ = SyncRange.LoadAsync(value);
        _ = RefreshAutomaticRepliesEntryAsync(value);
        OnPropertyChanged(nameof(IsImapServer));
        OnPropertyChanged(nameof(HasMailAccess));
        OnPropertyChanged(nameof(HasCalendarAccess));
        OnPropertyChanged(nameof(HasContactAccess));
        OnPropertyChanged(nameof(HasTaskAccess));
        OnPropertyChanged(nameof(IsTaskReauthorizationRequired));
        OnPropertyChanged(nameof(IsContactReauthorizationRequired));
        OnPropertyChanged(nameof(IsOAuthCapabilityEditable));
        OnPropertyChanged(nameof(IsSharedMailboxesEntryVisible));
        OnPropertyChanged(nameof(IsCapabilityEditable));
        OnPropertyChanged(nameof(IsCapabilityReauthenticationNoticeVisible));
        NotifyExchangeSettingsChanged();
        OnPropertyChanged(nameof(IsSenderNameEditable));
        OnPropertyChanged(nameof(IsPop3Account));
        OnPropertyChanged(nameof(ServerSettingsTitle));
        OnPropertyChanged(nameof(ServerSettingsDescription));
        OnPropertyChanged(nameof(ContactIntegrationSourceText));
        OnPropertyChanged(nameof(TaskIntegrationSourceText));
        OnPropertyChanged(nameof(HasProfilePicture));
        OnPropertyChanged(nameof(CanRefreshProfilePicture));
        OnPropertyChanged(nameof(ProfilePictureDescription));
        OnPropertyChanged(nameof(DeleteAccountDescription));
        OnPropertyChanged(nameof(IsCalendarSynchronizationConfigurable));
        ChangeProfilePictureCommand.NotifyCanExecuteChanged();
        RemoveProfilePictureCommand.NotifyCanExecuteChanged();
        RefreshProfilePictureCommand.NotifyCanExecuteChanged();
        IsMailCapabilitySelected = value?.IsMailAccessGranted == true;
        IsCalendarCapabilitySelected = value?.IsCalendarAccessGranted == true;
        IsContactsCapabilitySelected = value?.IsContactAccessEnabled == true;
        IsTasksCapabilitySelected = value?.IsTaskAccessEnabled == true;
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (!isLoaded || Account is null) return;
        if (_isReloadingCalendars && e.PropertyName == nameof(SelectedPrimaryCalendar)) return;
        if (e.PropertyName is not (nameof(IsFocusedInboxEnabled) or nameof(IsAppendMessageSettinEnabled) or
            nameof(IsSignatureEnabled) or nameof(IsJumpListEnabled) or nameof(IsNotificationContentHidden) or
            nameof(SelectedPrimaryCalendar))) return;

        var write = PersistPreferenceChangeAsync(e.PropertyName, Account);
        lock (_preferenceWriteGate)
            _preferenceWrites = _preferenceWrites.IsCompleted ? write : Task.WhenAll(_preferenceWrites, write);
    }

    private async Task PersistPreferenceChangeAsync(string propertyName, MailAccount account)
    {
        try
        {
        switch (propertyName)
        {
            case nameof(IsFocusedInboxEnabled) when IsFocusedInboxSupportedForAccount:
                account.Preferences.IsFocusedInboxEnabled = IsFocusedInboxEnabled;
                await _accountService.UpdateAccountAsync(account);
                await _notificationBuilder.UpdateTaskbarIconBadgeAsync();
                break;
            case nameof(IsAppendMessageSettinEnabled):
                account.Preferences.ShouldAppendMessagesToSentFolder = IsAppendMessageSettinEnabled;
                await _accountService.UpdateAccountAsync(account);
                break;
            case nameof(IsSignatureEnabled):
                account.Preferences.IsSignatureEnabled = IsSignatureEnabled;
                await _accountService.UpdateAccountAsync(account);
                break;
            case nameof(IsJumpListEnabled):
                account.Preferences.IsJumpListEnabled = IsJumpListEnabled;
                await _accountService.UpdateAccountAsync(account);
                break;
            case nameof(IsNotificationContentHidden):
                account.Preferences.HideNotificationContent = IsNotificationContentHidden;
                await _accountService.UpdateAccountAsync(account);
                break;
            case nameof(SelectedPrimaryCalendar) when SelectedPrimaryCalendar != null:
                foreach (var calendar in AccountCalendars)
                {
                    calendar.IsPrimary = calendar.Id == SelectedPrimaryCalendar.Id;
                }

                await _calendarService.SetPrimaryCalendarAsync(account.Id, SelectedPrimaryCalendar.Id);
                break;
        }
        }
        catch (Exception)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.MacOSMail_OperationFailed, InfoBarMessageType.Error);
        }
    }

    private AccountCapabilityOption ResolveCapabilityOption(bool isMailAccessGranted, bool isCalendarAccessGranted)
        => CapabilityOptions.FirstOrDefault(option =>
            option.IsMailAccessGranted == isMailAccessGranted &&
            option.IsCalendarAccessGranted == isCalendarAccessGranted)
           // Preserve contacts/tasks-only state without adding a legacy picker choice.
           ?? new AccountCapabilityOption(isMailAccessGranted, isCalendarAccessGranted, string.Empty);

    private async Task UpdateOAuthCapabilityAsync(AccountCapabilityOption selectedOption)
    {
        var previousMailAccess = Account.IsMailAccessGranted;
        var previousCalendarAccess = Account.IsCalendarAccessGranted;
        var requiresReauthorization = IsOAuthCapabilityEditable &&
                                      (selectedOption.IsMailAccessGranted != previousMailAccess ||
                                       selectedOption.IsCalendarAccessGranted != previousCalendarAccess);

        try
        {
            if (requiresReauthorization)
            {
                Account.IsMailAccessGranted = selectedOption.IsMailAccessGranted;
                Account.IsCalendarAccessGranted = selectedOption.IsCalendarAccessGranted;

                await _synchronizationManager.HandleAuthorizationAsync(
                    Account.ProviderType,
                    Account,
                    forceInteractive: true);
            }
        }
        catch
        {
            Account.IsMailAccessGranted = previousMailAccess;
            Account.IsCalendarAccessGranted = previousCalendarAccess;
            throw;
        }

        Account.IsMailAccessGranted = selectedOption.IsMailAccessGranted;
        Account.IsCalendarAccessGranted = selectedOption.IsCalendarAccessGranted;

        await _accountService.UpdateAccountAsync(Account);

        if (selectedOption.IsMailAccessGranted && !previousMailAccess)
        {
            var profileResult = await _synchronizationManager.SynchronizeProfileAsync(Account.Id);
            if (profileResult.ProfileInformation != null)
                await _accountService.UpdateProfileInformationAsync(Account.Id, profileResult.ProfileInformation);
            await _synchronizationManager.SynchronizeMailAsync(new MailSynchronizationOptions
            {
                AccountId = Account.Id,
                Type = MailSynchronizationType.FullFolders
            });

            if (_providers.GetTraits(Account).SupportsCategorySync)
            {
                await _synchronizationManager.SynchronizeMailAsync(new MailSynchronizationOptions
                {
                    AccountId = Account.Id,
                    Type = MailSynchronizationType.Categories
                });
            }

            if (!string.IsNullOrWhiteSpace(Account.Address))
            {
                var aliases = await _accountService.GetAccountAliasesAsync(Account.Id);
                var hasRootAlias = aliases.Any(alias => alias.IsRootAlias);

                if (!hasRootAlias)
                {
                    await _accountService.CreateRootAliasAsync(Account.Id, Account.Address);
                }
            }

            await _synchronizationManager.SynchronizeMailAsync(new MailSynchronizationOptions
            {
                AccountId = Account.Id,
                Type = MailSynchronizationType.Alias
            });
        }

        if (selectedOption.IsCalendarAccessGranted && !previousCalendarAccess)
        {
            await _synchronizationManager.SynchronizeCalendarAsync(new CalendarSynchronizationOptions
            {
                AccountId = Account.Id,
                Type = CalendarSynchronizationType.CalendarMetadata
            });
        }

        var refreshedAccount = await _accountService.GetAccountAsync(Account.Id);

        await ExecuteUIThread(() =>
        {
            Account = refreshedAccount;
            AccountName = refreshedAccount.Name;
            SenderName = refreshedAccount.SenderName;
            EnsureSelectedTabForCapabilities();
        });
    }

    /// <summary>
    /// Revoking a capability hides its tab, so a selection left pointing at it would show an empty
    /// page. Fall back to the first tab the account still has.
    /// </summary>
    private void EnsureSelectedTabForCapabilities()
    {
        var isSelectedTabAvailable = (AccountDetailsTab)SelectedTabIndex switch
        {
            AccountDetailsTab.Mail => HasMailAccess,
            AccountDetailsTab.Calendar => HasCalendarAccess,
            AccountDetailsTab.People => HasContactAccess,
            AccountDetailsTab.ToDo => HasTaskAccess,
            _ => true
        };

        if (isSelectedTabAvailable)
            return;

        SelectedTabIndex = (int)(HasMailAccess ? AccountDetailsTab.Mail
            : HasCalendarAccess ? AccountDetailsTab.Calendar
            : HasContactAccess ? AccountDetailsTab.People
            : HasTaskAccess ? AccountDetailsTab.ToDo
            : AccountDetailsTab.General);
    }
}

public sealed class AccountCalendarShowAsOption
{
    public CalendarItemShowAs ShowAs { get; }
    public string DisplayText { get; }

    public AccountCalendarShowAsOption(CalendarItemShowAs showAs, string displayText)
    {
        ShowAs = showAs;
        DisplayText = displayText;
    }
}

public sealed class AccountCapabilityOption
{
    public bool IsMailAccessGranted { get; }
    public bool IsCalendarAccessGranted { get; }
    public string DisplayText { get; }

    public AccountCapabilityOption(bool isMailAccessGranted, bool isCalendarAccessGranted, string displayText)
    {
        IsMailAccessGranted = isMailAccessGranted;
        IsCalendarAccessGranted = isCalendarAccessGranted;
        DisplayText = displayText;
    }
}

public partial class AccountCalendarSettingsItemViewModel : ObservableObject
{
    public AccountCalendar Calendar { get; }
    public ObservableCollection<AccountCalendarShowAsOption> ShowAsOptions { get; }
    public List<AppColorViewModel> AvailableColors { get; }

    public string Name => Calendar.Name;
    public string TimeZone => Calendar.TimeZone;
    public string BackgroundColorHex => Calendar.BackgroundColorHex;
    public bool IsSynchronizationConfigurable { get; }

    /// <summary>Added from a file or the holiday list, so the user can remove it.</summary>
    public bool IsAdded => Calendar.IsAdded;

    /// <summary>New events can be created, so the values they start with matter. An added read-only calendar never gets one.</summary>
    public bool HasNewEventDefaults => !Calendar.IsAdded || !Calendar.IsReadOnly;

    [ObservableProperty]
    public partial bool IsSynchronizationEnabled { get; set; }

    [ObservableProperty]
    public partial AccountCalendarShowAsOption SelectedShowAsOption { get; set; }

    [ObservableProperty]
    public partial AppColorViewModel SelectedColor { get; set; }

    public List<CalendarDefaultReminderOption> DefaultReminderOptions { get; }

    [ObservableProperty]
    public partial CalendarDefaultReminderOption SelectedDefaultReminderOption { get; set; }

    public AccountCalendarSettingsItemViewModel(AccountCalendar calendar,
                                                ObservableCollection<AccountCalendarShowAsOption> showAsOptions,
                                                List<AppColorViewModel> availableColors,
                                                bool isSynchronizationConfigurable,
                                                List<CalendarDefaultReminderOption> defaultReminderOptions)
    {
        DefaultReminderOptions = defaultReminderOptions;
        SelectedDefaultReminderOption = CalendarDefaultReminderOption.FindSelected(defaultReminderOptions, calendar.DefaultReminderInSeconds);
        Calendar = calendar;
        ShowAsOptions = showAsOptions;
        AvailableColors = availableColors;
        IsSynchronizationConfigurable = isSynchronizationConfigurable;
        IsSynchronizationEnabled = calendar.IsSynchronizationEnabled;
        SelectedShowAsOption = showAsOptions.FirstOrDefault(option => option.ShowAs == calendar.DefaultShowAs) ?? showAsOptions.FirstOrDefault();
        SelectedColor = availableColors.FirstOrDefault(color => string.Equals(color.Hex, calendar.BackgroundColorHex, StringComparison.OrdinalIgnoreCase))
            ?? new AppColorViewModel(calendar.BackgroundColorHex ?? ColorHelpers.GenerateFlatColorHex());
    }

    public void SetBackgroundColor(AppColorViewModel color)
    {
        SelectedColor = color;
        Calendar.BackgroundColorHex = color.Hex;
        OnPropertyChanged(nameof(BackgroundColorHex));
    }
}
