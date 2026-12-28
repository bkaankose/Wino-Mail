using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.ModeSwitcher;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// Hosts the library's <see cref="WinoModeSwitcher"/> in the navigation pane footer. It maps
/// the switcher items to <see cref="WinoApplicationMode"/>, hides the modes no account
/// provides, mirrors the mode of the window it is in as the selection, and switches that
/// window when the user picks a mode another window does not show.
/// </summary>
public sealed partial class AppModeSwitcherControl : UserControl, IRecipient<LanguageChanged>
{
    private readonly IStatePersistanceService _statePersistenceService;
    private readonly IShellWindowNavigation _shellNavigation;
    private readonly ShellWindowRegistry _shellWindows;
    private readonly IAppModeReadinessService _readinessService;
    private readonly IPreferencesService _preferencesService;
    private readonly WinoModeSwitcherItem[] _modeItems;

    private AppModeVisibility? _visibility;
    private int _visibilityRequestId;
    private ShellWindow? _window;
    private WinoApplicationMode? _contextMode;

    [GeneratedDependencyProperty(DefaultValue = Orientation.Horizontal)]
    public partial Orientation Orientation { get; set; }

    public AppModeSwitcherControl()
    {
        _statePersistenceService = WinoApplication.Current.Services.GetRequiredService<IStatePersistanceService>();
        _shellNavigation = WinoApplication.Current.Services.GetRequiredService<IShellWindowNavigation>();
        _shellWindows = WinoApplication.Current.Services.GetRequiredService<ShellWindowRegistry>();
        _readinessService = WinoApplication.Current.Services.GetRequiredService<IAppModeReadinessService>();
        _preferencesService = WinoApplication.Current.Services.GetRequiredService<IPreferencesService>();

        InitializeComponent();
        ApplyLabels();

        // Same order as AppModeVisibility.SwitchableModes.
        _modeItems = [MailModeItem, CalendarModeItem, ContactsModeItem, ToDoModeItem];

        // Registered for the control's lifetime, not on Loaded: a re-parented control can get its
        // Unloaded after the new Loaded, which would leave it unregistered. The messenger holds it weakly.
        WeakReferenceMessenger.Default.Register<LanguageChanged>(this);
    }

    public void Receive(LanguageChanged message) => DispatcherQueue.TryEnqueue(ApplyLabels);

    private void ApplyLabels()
    {
        MailModeItem.Label = Translator.KeyboardShortcuts_ModeMail;
        CalendarModeItem.Label = Translator.KeyboardShortcuts_ModeCalendar;
        ContactsModeItem.Label = Translator.ContactsPage_Title;
        ToDoModeItem.Label = Translator.ToDoPage_Title;
        SettingsModeItem.Label = Translator.MenuSettings;
        OpenInNewWindowItem.Text = Translator.AppModeSwitcher_OpenInNewWindow;
    }

    private WinoApplicationMode CurrentMode => _window?.State.Mode ?? _statePersistenceService.ApplicationMode;

    partial void OnOrientationPropertyChanged(DependencyPropertyChangedEventArgs e) => Switcher.Orientation = Orientation;

    private void ControlLoaded(object sender, RoutedEventArgs e)
    {
        DetachWindow();
        _window = _shellWindows.FindFor(XamlRoot);

        if (_window != null)
            _window.State.PropertyChanged += WindowStatePropertyChanged;

        _readinessService.ReadinessInvalidated += ReadinessInvalidated;
        _preferencesService.PreferenceChanged += PreferenceChanged;

        ApplySelectionStyle();
        ApplyPresentation();
        ApplyLayout();
        _ = RefreshVisibilityAsync();
    }

    private void ControlUnloaded(object sender, RoutedEventArgs e)
    {
        DetachWindow();
        _readinessService.ReadinessInvalidated -= ReadinessInvalidated;
        _preferencesService.PreferenceChanged -= PreferenceChanged;
    }

    private void PreferenceChanged(object? sender, string propertyName)
    {
        if (propertyName == nameof(IPreferencesService.ModeSwitcherStyle))
            DispatcherQueue.TryEnqueue(ApplySelectionStyle);
        else if (propertyName == nameof(IPreferencesService.IsFlatLayoutEnabled))
            DispatcherQueue.TryEnqueue(ApplyPresentation);
    }

    // The flat layout drops the floating card; the line on top uses the flat separator colour.
    private void ApplyPresentation()
        => Switcher.Presentation = _preferencesService.IsFlatLayoutEnabled ? WinoModeSwitcherPresentation.Flush : WinoModeSwitcherPresentation.Card;

    private void ApplySelectionStyle()
        => Switcher.SelectionStyle = _preferencesService.ModeSwitcherStyle switch
        {
            ModeSwitcherStyle.Raised => WinoModeSwitcherSelectionStyle.NeutralWithIndicator,
            ModeSwitcherStyle.Tinted => WinoModeSwitcherSelectionStyle.AccentTintNeutralGlyph,
            ModeSwitcherStyle.Accent => WinoModeSwitcherSelectionStyle.AccentTint,
            _ => WinoModeSwitcherSelectionStyle.IndicatorOnly,
        };

    private void DetachWindow()
    {
        if (_window != null)
            _window.State.PropertyChanged -= WindowStatePropertyChanged;

        _window = null;
    }

    private void WindowStatePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellWindowState.Mode))
            return;

        DispatcherQueue.TryEnqueue(() => UpdateSelection(CurrentMode));
    }

    private void ReadinessInvalidated(object sender, EventArgs e) => _ = RefreshVisibilityAsync();

    private async Task RefreshVisibilityAsync()
    {
        var requestId = Interlocked.Increment(ref _visibilityRequestId);
        var visibility = await _readinessService.GetVisibilityAsync();

        DispatcherQueue.TryEnqueue(() =>
        {
            if (requestId != _visibilityRequestId || visibility.Equals(_visibility))
                return;

            _visibility = visibility;
            ApplyLayout();
        });
    }

    /// <summary>
    /// Nothing shows until the first visibility result so a reduced set never flashes as the
    /// five-mode switcher first.
    /// </summary>
    private void ApplyLayout()
    {
        if (_visibility == null)
        {
            Switcher.Visibility = Visibility.Collapsed;
            return;
        }

        for (var index = 0; index < _modeItems.Length; index++)
        {
            _modeItems[index].IsVisible = _visibility.IsVisible(AppModeVisibility.SwitchableModes[index]);
        }

        Switcher.Visibility = Visibility.Visible;
        UpdateSelection(CurrentMode);
    }

    private void UpdateSelection(WinoApplicationMode mode)
    {
        var item = GetItem(mode);
        Switcher.SelectedItem = item != null && item.IsVisible ? item : null;
    }

    private void SwitcherItemInvoked(object sender, WinoModeSwitcherItemInvokedEventArgs e)
    {
        var mode = GetMode(e.Item);

        if (mode == CurrentMode || _window == null)
            return;

        // A mode another window shows is focused there, and this window keeps its own mode. The switcher has
        // already selected the picked item, so the selection follows the window again.
        _shellNavigation.ActivateMode(_window, mode, null);
        UpdateSelection(CurrentMode);
    }

    private void SwitcherItemContextRequested(object? sender, WinoModeSwitcherItemContextRequestedEventArgs e)
    {
        var mode = GetMode(e.Item);

        if (mode == WinoApplicationMode.Settings || mode == CurrentMode)
            return;

        _contextMode = mode;

        if (e.Position is { } position)
            ModeItemFlyout.ShowAt(e.Anchor, position);
        else
            ModeItemFlyout.ShowAt(e.Anchor);

        e.Handled = true;
    }

    private void OpenInNewWindowClicked(object sender, RoutedEventArgs e)
    {
        if (_contextMode is not { } mode)
            return;

        _contextMode = null;
        _ = ((App)Application.Current).OpenModeInOwnWindowAsync(mode);
    }

    private WinoApplicationMode GetMode(WinoModeSwitcherItem item)
    {
        if (ReferenceEquals(item, SettingsModeItem))
            return WinoApplicationMode.Settings;

        var index = Array.IndexOf(_modeItems, item);
        return index >= 0 ? AppModeVisibility.SwitchableModes[index] : WinoApplicationMode.Mail;
    }

    private WinoModeSwitcherItem? GetItem(WinoApplicationMode mode)
    {
        if (mode == WinoApplicationMode.Settings)
            return SettingsModeItem;

        var index = Array.IndexOf(AppModeVisibility.SwitchableModes, mode);
        return index >= 0 ? _modeItems[index] : null;
    }
}
