#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Models.DeviceAi;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.ViewModels.DeviceAi;

/// <summary>
/// Settings › General › On-Device AI: Wino's own local models (Wino Pro) and the free features of the operating system's
/// text model, with the reason at the top when that model cannot be used.
/// </summary>
public partial class OnDeviceAiPageViewModel : CoreBaseViewModel
{
    private readonly IPreferencesService _preferences;
    private readonly IPlatformCapabilities _capabilities;
    private readonly ILocalAiAvailability _localAi;
    private readonly IDeviceAiService _deviceAi;

    public OnDeviceAiPageViewModel(
        IMessenger messenger,
        IPreferencesService preferences,
        IPlatformCapabilities capabilities,
        ILocalAiAvailability localAi,
        IDeviceAiService deviceAi) : base(messenger)
    {
        _preferences = preferences;
        _capabilities = capabilities;
        _localAi = localAi;
        _deviceAi = deviceAi;
    }

    public bool IsWinoAiSectionVisible => SettingAvailability.IsAvailable(PlatformSetting.LocalAi, _capabilities);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeWinoAi), nameof(IsWinoAiEnabled), nameof(IsWinoAiPlanNeeded))]
    public partial bool IsWinoAiUnsupported { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeWinoAi), nameof(IsWinoAiEnabled), nameof(IsWinoAiPlanNeeded))]
    public partial bool IsWinoAiFailed { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeWinoAi), nameof(IsWinoAiEnabled), nameof(IsWinoAiPlanNeeded))]
    public partial bool HasWinoAiPlan { get; private set; } = true;

    public bool IsWinoAiPlanNeeded => !HasWinoAiPlan && !IsWinoAiUnsupported && !IsWinoAiFailed;

    public bool CanChangeWinoAi => HasWinoAiPlan && !IsWinoAiUnsupported && !IsWinoAiFailed;

    /// <summary>Off while the features cannot run; the stored choice is kept for when they can.</summary>
    public bool IsWinoAiEnabled
    {
        get => CanChangeWinoAi && _preferences.IsLocalAiEnabled;
        set
        {
            if (!CanChangeWinoAi || _preferences.IsLocalAiEnabled == value)
                return;

            _preferences.IsLocalAiEnabled = value;
            OnPropertyChanged();
        }
    }

    public DeviceTextModelKind DeviceModelKind => _deviceAi.Kind;

    public string DeviceSectionTitle => _deviceAi.Kind == DeviceTextModelKind.AppleIntelligence
        ? Translator.OnDeviceAi_Apple_Section
        : Translator.OnDeviceAi_Windows_Section;

    public string DeviceSwitchTitle => _deviceAi.Kind == DeviceTextModelKind.AppleIntelligence
        ? Translator.OnDeviceAi_Apple_Enable_Title
        : Translator.OnDeviceAi_Windows_Enable_Title;

    public string DeviceSwitchDescription => _deviceAi.Kind == DeviceTextModelKind.AppleIntelligence
        ? Translator.OnDeviceAi_Apple_Enable_Description
        : Translator.OnDeviceAi_Windows_Enable_Description;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDeviceProblem), nameof(DeviceProblemSeverity), nameof(IsDeviceSectionVisible),
        nameof(IsDownloadVisible), nameof(IsDownloading), nameof(IsOpenSystemSettingsVisible))]
    public partial DeviceTextModelStatus DeviceStatus { get; private set; } = new(DeviceTextModelState.Unknown);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDeviceProblem))]
    public partial string DeviceProblemText { get; private set; } = string.Empty;

    /// <summary>From 0 to 100; 0 while the system reports no progress yet.</summary>
    [ObservableProperty]
    public partial double DownloadPercent { get; private set; }

    public bool HasDeviceProblem => DeviceProblemText.Length > 0;

    public InfoBarMessageType DeviceProblemSeverity => DeviceStatus.State switch
    {
        DeviceTextModelState.Failed => InfoBarMessageType.Error,
        DeviceTextModelState.TurnedOffInSystem => InfoBarMessageType.Warning,
        _ => InfoBarMessageType.Information
    };

    /// <summary>The switches stay changeable while the model is missing, and are gone where it can never run.</summary>
    public bool IsDeviceSectionVisible => _deviceAi.Kind != DeviceTextModelKind.None
        && DeviceStatus.State is not (DeviceTextModelState.Unknown or DeviceTextModelState.Unsupported or DeviceTextModelState.SystemUpdateNeeded);

    public bool IsDownloadVisible => _deviceAi.CanDownload
        && DeviceStatus.State is DeviceTextModelState.DownloadNeeded or DeviceTextModelState.Failed;

    public bool IsDownloading => DeviceStatus.State == DeviceTextModelState.Downloading;

    public bool IsOpenSystemSettingsVisible => _deviceAi.CanOpenSystemSettings
        && (DeviceStatus.State == DeviceTextModelState.TurnedOffInSystem
            || (DeviceStatus.State == DeviceTextModelState.DownloadNeeded && !_deviceAi.CanDownload));

    /// <summary>Which accounts Wino Intelligence reads instead; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCoverage))]
    public partial string CoverageText { get; private set; } = string.Empty;

    public bool HasCoverage => CoverageText.Length > 0;

    /// <summary>False when Wino Intelligence reads every account, so nothing is left for the device model.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeShortSummary))]
    public partial bool CanChangeDeviceAi { get; private set; } = true;

    public bool CanChangeShortSummary => CanChangeDeviceAi && IsDeviceAiEnabled;

    public bool IsDeviceAiEnabled
    {
        get => _preferences.IsDeviceAiEnabled;
        set
        {
            if (_preferences.IsDeviceAiEnabled == value)
                return;

            _preferences.IsDeviceAiEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CanChangeShortSummary));
        }
    }

    public bool IsShortSummaryEnabled
    {
        get => _preferences.IsDeviceSummaryEnabled;
        set
        {
            if (_preferences.IsDeviceSummaryEnabled == value)
                return;

            _preferences.IsDeviceSummaryEnabled = value;
            OnPropertyChanged();
        }
    }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        try
        {
            await InitializeNavigationAsync(mode, parameters);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "The On-Device AI page could not read its state");
        }
    }

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        Detach();
        _localAi.StateChanged += LocalAiStateChanged;
        _deviceAi.StatusChanged += DeviceStatusChanged;

        await ExecuteUIThread(ApplyDeviceStatus);
        await RefreshAsync();
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        Detach();
    }

    /// <summary>Asks for every state again. The heads also call it when the app returns from the system settings.</summary>
    public async Task RefreshAsync()
    {
        if (IsWinoAiSectionVisible)
        {
            await _localAi.ProbeAsync();
            await ExecuteUIThread(ApplyLocalAiState);
        }

        if (_deviceAi.Kind == DeviceTextModelKind.None)
            return;

        await _deviceAi.RefreshAsync();
        var coverage = await _deviceAi.GetCoverageAsync();
        await ExecuteUIThread(() =>
        {
            ApplyDeviceStatus();
            ShowCoverage(coverage);
        });
    }

    public void ShowCoverage(DeviceAiCoverage coverage)
    {
        CanChangeDeviceAi = !coverage.CoversEveryAccount;
        CoverageText = coverage switch
        {
            { CoversEveryAccount: true } => Translator.OnDeviceAi_CoveredAll,
            { CoveredAccountNames.Count: > 0 } => string.Format(Translator.OnDeviceAi_CoveredFormat, string.Join(", ", coverage.CoveredAccountNames)),
            _ => string.Empty
        };
    }

    [RelayCommand]
    private void OpenPlans() => Messenger.Send(new SettingsRootNavigationRequested(WinoPage.WinoAccountManagementPage));

    [RelayCommand]
    private Task DownloadModelAsync() => _deviceAi.DownloadAsync();

    [RelayCommand]
    private Task OpenSystemSettingsAsync() => _deviceAi.OpenSystemSettingsAsync();

    private void Detach()
    {
        _localAi.StateChanged -= LocalAiStateChanged;
        _deviceAi.StatusChanged -= DeviceStatusChanged;
    }

    private void LocalAiStateChanged(object? sender, EventArgs e) => _ = ExecuteUIThread(ApplyLocalAiState);

    private void DeviceStatusChanged(object? sender, EventArgs e) => _ = ExecuteUIThread(ApplyDeviceStatus);

    private void ApplyLocalAiState()
    {
        var state = _localAi.State;
        IsWinoAiUnsupported = state == LocalAiState.Unsupported;
        IsWinoAiFailed = state == LocalAiState.RuntimeFailed;
        HasWinoAiPlan = _localAi.IsEntitled;
        OnPropertyChanged(nameof(IsWinoAiEnabled));
    }

    private void ApplyDeviceStatus()
    {
        DeviceProblemText = DeviceAiText.Problem(_deviceAi.Kind, _deviceAi.Status, _deviceAi.DownloadProgress);
        DownloadPercent = _deviceAi.DownloadProgress * 100;
        DeviceStatus = _deviceAi.Status;
    }
}
