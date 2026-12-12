#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Validation;
using Wino.Mail.ViewModels.Data;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Address-first account setup: one step at a time (<see cref="Step"/>) with a known-so-far card above it, and one
/// review step where every app the account can serve is switched on or off. Nothing is written to the database before Add account; native sign-ins, OAuth sessions and passwords live here
/// until then and are discarded when the user goes back past the sign-in, changes the address, or leaves the page.
/// </summary>
public partial class AccountSetupPageViewModel : CoreBaseViewModel
{
    private readonly IOrganizationPolicyProvider? _organizationPolicy;
    private readonly IAccountService _accountService;
    private readonly IAccountRouteResolver _routeResolver;
    private readonly IAccountSetupRunner _setupRunner;
    private readonly IKnownImapProviderCatalog _providerCatalog;
    private readonly INewThemeService _themeService;
    private readonly IMailDialogService _dialogService;
    private readonly ISpecialImapProviderConfigResolver _specialImapProviderConfigResolver;
    private readonly ISynchronizationManager _synchronizationManager;
    private readonly ICalDavClient _calDavClient;
    private readonly ICardDavClient? _cardDavClient;
    private readonly IOAuthTokenService? _oauthTokenService;
    private readonly IDavOAuthAuthenticationProvider? _davOAuthAuthenticationProvider;
    private readonly IExternalLauncher? _externalLauncher;
    private readonly IExchangeInteractiveSignInService? _exchangeSignInService;
    private readonly IExchangeConnectionTester? _exchangeConnectionTester;
    private readonly IMailServerTestService? _mailServerTestService;
    private readonly IMailProviderRegistry _providers;

    private ProviderSelectionHostMode _hostMode = ProviderSelectionHostMode.Wizard;
    private CancellationTokenSource? _operation;

    public WelcomeWizardContext WizardContext { get; }

    /// <summary>Set by heads that render the browser sign-in option; without it the IMAP option (a) is never offered.</summary>
    public bool IsSecureSignInSupportedByHost { get; set; }

    public List<AppColorViewModel> AvailableColors { get; private set; } = [];

    [ObservableProperty]
    public partial AccountSetupPhase Phase { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignInWithProviderCommand))]
    public partial string AccountName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ContinueCommand))]
    [NotifyCanExecuteChangedFor(nameof(PrimaryCommand))]
    public partial string EmailAddress { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsColorSelected))]
    public partial AppColorViewModel? SelectedColor { get; set; }

    /// <summary>The address step's error under the email field: an invalid address or one Wino already has.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIdentityError))]
    public partial string IdentityError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountNameError))]
    public partial string AccountNameError { get; set; } = string.Empty;

    /// <summary>Local account setup: a name, then calendar, contacts and To Do on this device. No address and no server.</summary>
    [ObservableProperty]
    public partial bool IsLocalOnlyMode { get; set; }

    public bool HasIdentityError => !string.IsNullOrWhiteSpace(IdentityError);
    public bool HasAccountNameError => !string.IsNullOrWhiteSpace(AccountNameError);

    private bool HasAccountName => !string.IsNullOrWhiteSpace(AccountName);

    public bool IsEmailFieldVisible => !IsLocalOnlyMode;
    public bool IsFooterVisible => Step == AccountSetupStep.Address && !IsLocalOnlyMode;

    public bool IsColorSelected => SelectedColor != null;

    public AccountSetupPageViewModel(
        IMessenger messenger,
        IAccountService accountService,
        IAccountRouteResolver routeResolver,
        IAccountSetupRunner setupRunner,
        IKnownImapProviderCatalog providerCatalog,
        INewThemeService themeService,
        IMailDialogService dialogService,
        ISpecialImapProviderConfigResolver specialImapProviderConfigResolver,
        ISynchronizationManager synchronizationManager,
        ICalDavClient calDavClient,
        WelcomeWizardContext wizardContext,
        IMailProviderRegistry providers,
        ICardDavClient? cardDavClient = null,
        IOAuthTokenService? oauthTokenService = null,
        IDavOAuthAuthenticationProvider? davOAuthAuthenticationProvider = null,
        IExternalLauncher? externalLauncher = null,
        IExchangeInteractiveSignInService? exchangeSignInService = null,
        IExchangeConnectionTester? exchangeConnectionTester = null,
        IMailServerTestService? mailServerTestService = null,
        IOrganizationPolicyProvider? organizationPolicy = null) : base(messenger)
    {
        _organizationPolicy = organizationPolicy;
        _accountService = accountService;
        _routeResolver = routeResolver;
        _setupRunner = setupRunner;
        _providerCatalog = providerCatalog;
        _themeService = themeService;
        _dialogService = dialogService;
        _specialImapProviderConfigResolver = specialImapProviderConfigResolver;
        _synchronizationManager = synchronizationManager;
        _calDavClient = calDavClient;
        _cardDavClient = cardDavClient;
        _oauthTokenService = oauthTokenService;
        _davOAuthAuthenticationProvider = davOAuthAuthenticationProvider;
        _externalLauncher = externalLauncher;
        _exchangeSignInService = exchangeSignInService;
        _exchangeConnectionTester = exchangeConnectionTester;
        _mailServerTestService = mailServerTestService;
        WizardContext = wizardContext;
        _providers = providers;

        SelectedInitialSynchronizationRange = InitialSynchronizationRanges.First(option => option.Range == InitialSynchronizationRange.SixMonths);
        Capabilities.PropertyChanged += OnCapabilitiesPropertyChanged;
        Checks.CollectionChanged += OnChecksCollectionChanged;
    }

    public bool IsSettingsHost => _hostMode == ProviderSelectionHostMode.SettingsAddAccount;

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        _hostMode = (parameters as ProviderSelectionNavigationContext)?.HostMode ?? ProviderSelectionHostMode.Wizard;
        OnPropertyChanged(nameof(IsSettingsHost));

        AvailableColors = _themeService.GetAvailableAccountColors()
            .Select(hex => new AppColorViewModel(hex))
            .ToList();
        OnPropertyChanged(nameof(AvailableColors));

        if (mode == NavigationMode.Back)
        {
            // Advanced setup took over; coming back starts again from the address the user typed.
            AccountName = WizardContext.AccountName ?? string.Empty;
            EmailAddress = WizardContext.EmailAddress ?? string.Empty;
            SelectedColor = AvailableColors.FirstOrDefault(color => color.Hex == WizardContext.AccountColorHex);
        }
        else
        {
            SelectedColor = null;
            WizardContext.Reset();
        }

        LoadImportedAccount(parameters as ProviderSelectionNavigationContext, mode == NavigationMode.Back);

        IsChoosingServerKind = false;
        Phase = AccountSetupPhase.Identity;
        NotifyPhaseLayoutChanged();
        RefreshProviderShelf();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        CancelOperation();

        if (Phase is not (AccountSetupPhase.Added or AccountSetupPhase.Adding))
            _ = DiscardSignInAsync();

        base.OnNavigatedFrom(mode, parameters);
    }

    [RelayCommand]
    private void SelectColor(string? hex)
        => SelectedColor = string.IsNullOrEmpty(hex) ? null : AvailableColors.FirstOrDefault(color => color.Hex == hex);

    private bool CanContinue() => Phase == AccountSetupPhase.Identity &&
                                  (IsLocalOnlyMode ? HasAccountName : !string.IsNullOrWhiteSpace(EmailAddress));

    [RelayCommand(CanExecute = nameof(CanContinue))]
    private async Task ContinueAsync()
    {
        IdentityError = string.Empty;
        AccountNameError = string.Empty;

        var name = AccountName?.Trim() ?? string.Empty;
        var address = EmailAddress?.Trim() ?? string.Empty;

        if (IsLocalOnlyMode)
        {
            if (name.Length == 0)
            {
                AccountNameError = Translator.AccountSetup_AccountNameRequired;
                return;
            }

            if (await IsAccountNameTakenAsync(name))
                return;

            SaveIdentityDraft();
            ConfigureLocalFeatures();
            BuildAppRows();
            Phase = AccountSetupPhase.Features;
            return;
        }

        if (!MailAccountAddressValidator.IsValid(address))
        {
            IdentityError = Translator.AccountSetup_EmailInvalid;
            return;
        }

        if (await IsAddressTakenAsync(address))
            return;

        if (BlockedByOrganizationMessage(address) is { } blockedMessage)
        {
            IdentityError = blockedMessage;
            return;
        }

        EmailAddress = address;
        SaveIdentityDraft();

        await ResolveAsync(address, GetImportedProviderChoice(address) ?? GetOrganizationProviderChoice(address));
    }

    private bool CanChangeAddress() => IsChangeAddressVisible;

    /// <summary>Returns to the address step and discards the route, the selections and any sign-in.</summary>
    [RelayCommand(CanExecute = nameof(CanChangeAddress))]
    private Task ChangeAddressAsync() => ReturnToAddressAsync();

    private async Task ReturnToAddressAsync()
    {
        CancelOperation();
        await DiscardSignInAsync();
        ClearRoute();

        IdentityError = string.Empty;
        AccountNameError = string.Empty;
        Phase = AccountSetupPhase.Identity;
    }

    [RelayCommand]
    private async Task StartLocalOnlyAsync()
    {
        CancelOperation();
        await DiscardSignInAsync();
        ClearRoute();

        IsLocalOnlyMode = true;
        IdentityError = string.Empty;
        AccountNameError = string.Empty;

        // The review asks for the name with the apps and the color, so a local account opens on it.
        SaveIdentityDraft();
        ConfigureLocalFeatures();
        BuildAppRows();
        Phase = AccountSetupPhase.Features;
        NotifyStepChanged();
    }

    private async Task LeaveLocalOnlyAsync()
    {
        CancelOperation();
        await DiscardSignInAsync();
        ClearRoute();

        IsLocalOnlyMode = false;
        IdentityError = string.Empty;
        AccountNameError = string.Empty;
        Phase = AccountSetupPhase.Identity;
        NotifyStepChanged();
    }

    [RelayCommand]
    private async Task CancelAsync()
    {
        CancelOperation();
        await DiscardSignInAsync();

        Messenger.Send(new BackBreadcrumNavigationRequested(NavigationTransitionEffect.FromLeft));

        // The welcome window opens the app only for a shown account; without this, accounts an abandoned import
        // already added would leave the user on the welcome page.
        if (IsImporting && !IsSettingsHost)
            ShowLastImportedAccount();
    }

    [RelayCommand]
    private async Task OpenHelpLinkAsync(string? url)
    {
        if (_externalLauncher == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return;

        try
        {
            await _externalLauncher.LaunchUriAsync(uri);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Opening an account setup help link failed.");
        }
    }

    private async Task<bool> IsAccountNameTakenAsync(string name)
    {
        try
        {
            if (!await _accountService.AccountNameExistsAsync(name))
                return false;

            AccountNameError = Translator.DialogMessage_AccountNameExistsMessage;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Checking the account name during setup failed.");
            return false;
        }
    }

    /// <summary>The message to show when the user's organization doesn't allow <paramref name="address"/>; null when it is allowed.</summary>
    private string? BlockedByOrganizationMessage(string? address)
    {
        var organization = _organizationPolicy?.Current;
        if (organization is null || organization.IsAccountAddressAllowed(address))
            return null;

        var domains = string.Join(", ", organization.AllowedAccountDomains);
        var contact = organization.SupportContactText;
        return contact.Length > 0
            ? string.Format(Translator.Business_AccountDomain_BlockedDetail, organization.OrganizationName, domains, contact)
            : string.Format(Translator.Business_AccountDomain_BlockedDetailNoContact, organization.OrganizationName, domains);
    }

    private async Task<bool> IsAddressTakenAsync(string address)
    {
        try
        {
            if (!await _accountService.AccountAddressExistsAsync(address))
                return false;

            IdentityError = Translator.DialogMessage_AccountAddressExistsMessage;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Checking the account address during setup failed.");
            return false;
        }
    }

    private void SaveIdentityDraft()
    {
        WizardContext.AccountName = AccountName?.Trim() ?? string.Empty;
        WizardContext.EmailAddress = IsLocalOnlyMode ? string.Empty : EmailAddress?.Trim() ?? string.Empty;
        WizardContext.AccountColorHex = SelectedColor?.Hex ?? string.Empty;
    }

    private CancellationTokenSource StartOperation()
    {
        CancelOperation();

        var operation = new CancellationTokenSource();
        _operation = operation;
        return operation;
    }

    private void CancelOperation()
    {
        var operation = _operation;
        _operation = null;

        try
        {
            operation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The operation finished and released its source between reading the field and cancelling it.
        }
    }

    partial void OnPhaseChanged(AccountSetupPhase value)
    {
        if (value != AccountSetupPhase.Resolving)
            _isDiscoveryShown = false;

        NotifyPhaseLayoutChanged();
    }

    partial void OnIsLocalOnlyModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsEmailFieldVisible));
        OnPropertyChanged(nameof(RouteShortTitle));
        OnPropertyChanged(nameof(IsProviderShelfVisible));
        ContinueCommand.NotifyCanExecuteChanged();
        PrimaryCommand.NotifyCanExecuteChanged();
    }

    partial void OnAccountNameChanged(string value)
    {
        if (HasAccountNameError)
            AccountNameError = string.Empty;

        // A local account's name is the strip's first line.
        if (IsLocalOnlyMode && Step != AccountSetupStep.Address)
            BuildKnownItems();
    }

    partial void OnEmailAddressChanged(string value)
    {
        if (HasIdentityError)
            IdentityError = string.Empty;

        RefreshProviderShelf();
    }

    private void NotifyPhaseLayoutChanged()
    {
        NotifyRoutingLayoutChanged();
        NotifyFeaturesLayoutChanged();
        NotifySignInLayoutChanged();
        NotifyProgressLayoutChanged();
        NotifyStepChanged();

        ContinueCommand.NotifyCanExecuteChanged();
        SignInWithProviderCommand.NotifyCanExecuteChanged();
        SignInWithBrowserCommand.NotifyCanExecuteChanged();
        CheckPasswordCommand.NotifyCanExecuteChanged();
        AddAccountCommand.NotifyCanExecuteChanged();
        NotifyExchangeSignInLayoutChanged();
    }
}
