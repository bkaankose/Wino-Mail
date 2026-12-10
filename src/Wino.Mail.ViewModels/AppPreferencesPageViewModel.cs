using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Translations;

namespace Wino.Mail.ViewModels;

/// <summary>
/// App-wide settings that belong to no single mode: display language, how Wino starts, and what
/// happens when the window is closed. Mail behavior lives on <see cref="MailPreferencesPageViewModel"/>
/// and the AI action languages live with Wino Intelligence.
/// </summary>
public partial class AppPreferencesPageViewModel : MailBaseViewModel
{
    private readonly IMailDialogService _dialogService;
    private readonly IStartupIntegrationService _startupIntegrationService;
    public IPlatformCapabilities PlatformCapabilities { get; }
    private readonly ITranslationService _translationService;
    private readonly ILocalAiAvailability _localAiAvailability;
    private readonly Suggestions.SmartSuggestionOptions _suggestionOptions;

    private bool _isLanguageInitialized;
    private string _selectedCloseBehaviorMode;

    public AppPreferencesPageViewModel(
        IMessenger messenger,
        IMailDialogService dialogService,
        IPreferencesService preferencesService,
        IStartupIntegrationService startupIntegrationService,
        IPlatformCapabilities platformCapabilities,
        ITranslationService translationService,
        ILocalAiAvailability localAiAvailability,
        Suggestions.SmartSuggestionOptions suggestionOptions = null) : base(messenger)
    {
        _suggestionOptions = suggestionOptions;
        _dialogService = dialogService;
        PreferencesService = preferencesService;
        _startupIntegrationService = startupIntegrationService;
        PlatformCapabilities = platformCapabilities;
        _translationService = translationService;
        _localAiAvailability = localAiAvailability;

        CloseBehaviorModes =
        [
            Translator.SettingsAppPreferences_ServerBackgroundingMode_MinimizeTray_Title,
            Translator.SettingsAppPreferences_ServerBackgroundingMode_Invisible_Title,
            Translator.SettingsAppPreferences_ServerBackgroundingMode_Terminate_Title
        ];

        _selectedCloseBehaviorMode = PlatformCapabilities.Tray
            ? CloseBehaviorModes[(int)PreferencesService.AppCloseBehavior]
            : CloseBehaviorModes[(int)AppCloseBehavior.Terminate];
    }

    public IPreferencesService PreferencesService { get; }

    /// <summary>
    /// How pages show the local model's suggestions, as an index of <see cref="Suggestions.SuggestionPresentation"/>.
    /// Not a preference: only Debug builds show it, to compare the designs, and it lasts until the app closes.
    /// </summary>
    public int SuggestionPresentationIndex
    {
        get => (int)(_suggestionOptions?.Presentation ?? Suggestions.SuggestionPresentation.Preview);
        set
        {
            if (_suggestionOptions is not null && Enum.IsDefined((Suggestions.SuggestionPresentation)value))
                _suggestionOptions.Presentation = (Suggestions.SuggestionPresentation)value;
        }
    }

    public bool IsLaunchAtSignInAvailable => SettingAvailability.IsAvailable(PlatformSetting.LaunchAtSignIn, PlatformCapabilities);
    public bool IsCloseBehaviorAvailable => SettingAvailability.IsAvailable(PlatformSetting.CloseBehavior, PlatformCapabilities);
    public bool IsStoreUpdateNotificationsAvailable => SettingAvailability.IsAvailable(PlatformSetting.StoreUpdateNotifications, PlatformCapabilities);
    public bool IsAppModeTaskbarIdentityAvailable => SettingAvailability.IsAvailable(PlatformSetting.AppModeTaskbarIdentity, PlatformCapabilities);
    public bool IsLocalAiSettingAvailable => SettingAvailability.IsAvailable(PlatformSetting.LocalAi, PlatformCapabilities);

    /// <summary>The AI Features runtime cannot run on this device; the switch is disabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeLocalAi))]
    public partial bool IsLocalAiUnsupported { get; set; }

    /// <summary>The AI Features runtime failed to start; the switch is disabled.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeLocalAi))]
    public partial bool IsLocalAiFailed { get; set; }

    public bool CanChangeLocalAi => !IsLocalAiUnsupported && !IsLocalAiFailed;

    [ObservableProperty]
    public partial List<string> CloseBehaviorModes { get; set; }

    [ObservableProperty]
    public partial List<AppLanguageModel> AvailableLanguages { get; set; } = [];

    [ObservableProperty]
    public partial AppLanguageModel SelectedLanguage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartupBehaviorEnabled))]
    [NotifyPropertyChangedFor(nameof(StartupBehaviorActionText))]
    public partial StartupBehaviorResult StartupBehaviorResult { get; set; }

    public bool IsStartupBehaviorEnabled => StartupBehaviorResult == StartupBehaviorResult.Enabled;

    /// <summary>The action the launch-at-sign-in button performs for the current state.</summary>
    public string StartupBehaviorActionText => IsStartupBehaviorEnabled
        ? Translator.SettingsAppPreferences_StartupBehavior_Disable
        : Translator.SettingsAppPreferences_StartupBehavior_Enable;

    public string SelectedCloseBehaviorMode
    {
        get => _selectedCloseBehaviorMode;
        set
        {
            if (!SetProperty(ref _selectedCloseBehaviorMode, value))
                return;

            var selectedIndex = CloseBehaviorModes.IndexOf(value);

            if (selectedIndex >= 0 && (PlatformCapabilities.Tray || selectedIndex == (int)AppCloseBehavior.Terminate))
            {
                PreferencesService.AppCloseBehavior = (AppCloseBehavior)selectedIndex;
            }
        }
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
        => await InitializeNavigationAsync(mode, parameters);

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);

        if (IsLocalAiSettingAvailable)
        {
            _localAiAvailability.StateChanged -= LocalAiStateChanged;
            _localAiAvailability.StateChanged += LocalAiStateChanged;
        }

        // Opening the page starts the runtime once, so a device that cannot run it shows the InfoBar.
        var localAiState = IsLocalAiSettingAvailable
            ? await _localAiAvailability.ProbeAsync()
            : LocalAiState.Unsupported;

        var availableLanguages = _translationService.GetAvailableLanguages();
        var startupBehaviorResult = PlatformCapabilities.StartupIntegration
            ? await _startupIntegrationService.GetCurrentBehaviorAsync()
            : StartupBehaviorResult.Unavailable;

        await ExecuteUIThread(() =>
        {
            AvailableLanguages = availableLanguages;
            SelectedLanguage = AvailableLanguages.Find(language => language.Language == PreferencesService.CurrentLanguage)
                               ?? (AvailableLanguages.Count > 0 ? AvailableLanguages[0] : null);
            _isLanguageInitialized = true;

            StartupBehaviorResult = startupBehaviorResult;
            ApplyLocalAiState(localAiState);
        });
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        _localAiAvailability.StateChanged -= LocalAiStateChanged;
    }

    private void LocalAiStateChanged(object? sender, EventArgs e)
    {
        var state = _localAiAvailability.State;
        _ = ExecuteUIThread(() => ApplyLocalAiState(state));
    }

    private void ApplyLocalAiState(LocalAiState state)
    {
        IsLocalAiUnsupported = state == LocalAiState.Unsupported;
        IsLocalAiFailed = state == LocalAiState.RuntimeFailed;
    }

    partial void OnSelectedLanguageChanged(AppLanguageModel value)
    {
        if (!_isLanguageInitialized || value == null)
            return;

        _ = _translationService.InitializeLanguageAsync(value.Language);
    }

    /// <summary>Allows an owned presentation to await language changes before releasing navigation.</summary>
    public async Task SelectLanguageAsync(AppLanguageModel value)
    {
        if (value == null) return;

        var previous = SelectedLanguage;
        _isLanguageInitialized = false;
        SelectedLanguage = value;
        try { await _translationService.InitializeLanguageAsync(value.Language); }
        catch
        {
            SelectedLanguage = previous;
            throw;
        }
        finally { _isLanguageInitialized = true; }
    }

    [RelayCommand(CanExecute = nameof(CanToggleStartupBehavior))]
    private async Task ToggleStartupBehaviorAsync()
    {
        if (!CanToggleStartupBehavior())
            return;

        if (IsStartupBehaviorEnabled)
            await DisableStartupAsync();
        else
            await EnableStartupAsync();

        OnPropertyChanged(nameof(IsStartupBehaviorEnabled));
        OnPropertyChanged(nameof(StartupBehaviorActionText));
    }

    private async Task EnableStartupAsync()
    {
        StartupBehaviorResult = await _startupIntegrationService.SetEnabledAsync(true);
        NotifyCurrentStartupState();
    }

    private async Task DisableStartupAsync()
    {
        StartupBehaviorResult = await _startupIntegrationService.SetEnabledAsync(false);
        NotifyCurrentStartupState();
    }

    private bool CanToggleStartupBehavior() => PlatformCapabilities.StartupIntegration;

    private void NotifyCurrentStartupState()
    {
        if (StartupBehaviorResult == StartupBehaviorResult.Enabled)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SettingsAppPreferences_LaunchAtSignIn_Enabled, InfoBarMessageType.Success);
        }
        else if (StartupBehaviorResult == StartupBehaviorResult.Disabled)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SettingsAppPreferences_LaunchAtSignIn_Disabled, InfoBarMessageType.Warning);
        }
        else if (StartupBehaviorResult == StartupBehaviorResult.DisabledByPolicy)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SettingsAppPreferences_LaunchAtSignIn_DisabledByPolicy, InfoBarMessageType.Warning);
        }
        else if (StartupBehaviorResult == StartupBehaviorResult.DisabledByUser)
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.SettingsAppPreferences_LaunchAtSignIn_DisabledByUser, InfoBarMessageType.Warning);
        }
        else
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.SettingsAppPreferences_StartupBehavior_FatalError, InfoBarMessageType.Error);
        }
    }
}
