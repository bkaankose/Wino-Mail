using System;
using System.Collections.Generic;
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
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.ViewModels.Common;

/// <summary>
/// Settings, General, Accessibility: the interface scale and the options for screen readers and keyboard use. There is
/// no master switch; each option works on its own and is off by default.
/// </summary>
public partial class AccessibilityPageViewModel : CoreBaseViewModel, IRecipient<PreferenceChangedMessage>
{
    private readonly IPreferencesService _preferences;
    private readonly IKeyboardShortcutService _shortcuts;
    private readonly IMailDialogService _dialogService;
    private bool _isLoadingPreferences;

    public AccessibilityPageViewModel(IMessenger messenger, IPreferencesService preferences, IKeyboardShortcutService shortcuts,
        IMailDialogService dialogService) : base(messenger)
    {
        _preferences = preferences;
        _shortcuts = shortcuts;
        _dialogService = dialogService;

        ShortcutRows = [.. AccessibilityShortcuts.Actions.Select(action => new AccessibilityShortcutRowViewModel(action))];
        LoadPreferences();
    }

    public ObservableCollection<AccessibilityShortcutRowViewModel> ShortcutRows { get; }

    // The default, which opens each message as before, comes first.
    public List<string> ArrowKeyOptions { get; } =
    [
        Translator.AccessibilityMode_ArrowKeys_OpenMessage,
        Translator.AccessibilityMode_ArrowKeys_MoveFocusOnly
    ];

    private static readonly int[] UiScalePercents = [80, 90, 100, 110, 125, 150];

    public List<string> UiScaleOptionLabels { get; } = [.. Array.ConvertAll(UiScalePercents, p => $"{p}%")];

    public int SelectedUiScaleIndex
    {
        get
        {
            var index = Array.IndexOf(UiScalePercents, _preferences.UiScalePercent);
            return index < 0 ? Array.IndexOf(UiScalePercents, 100) : index;
        }
        set
        {
            if (value < 0 || value >= UiScalePercents.Length || UiScalePercents[value] == _preferences.UiScalePercent)
                return;

            _preferences.UiScalePercent = UiScalePercents[value];
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial bool IsStartInListEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsFocusListAfterFolderEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsKeepFocusAfterRemovalEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsPaneKeysEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsAnnounceResultsEnabled { get; set; }

    [ObservableProperty]
    public partial int SelectedArrowKeyOptionIndex { get; set; }

    [ObservableProperty]
    public partial bool IsEnterOpensTextEnabled { get; set; }

    [ObservableProperty]
    public partial bool IsFewerTabStopsEnabled { get; set; }

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        await LoadShortcutRowsAsync();
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<PreferenceChangedMessage>(this);
        _shortcuts.KeyboardShortcutsChanged += ShortcutsChanged;
    }

    protected override void UnregisterRecipients()
    {
        base.UnregisterRecipients();
        Messenger.Unregister<PreferenceChangedMessage>(this);
        _shortcuts.KeyboardShortcutsChanged -= ShortcutsChanged;
    }

    // Turning the keys on seeds their defaults in the background; the rows follow once that is stored.
    private void ShortcutsChanged(object? sender, EventArgs e) => _ = LoadShortcutRowsAsync();

    // A restore can change the stored values while the page is open.
    public void Receive(PreferenceChangedMessage message)
    {
        if (message.PropertyName == nameof(IPreferencesService.UiScalePercent))
        {
            _ = ExecuteUIThread(() => OnPropertyChanged(nameof(SelectedUiScaleIndex)));
            return;
        }

        if (!AccessibilityBehavior.IsAccessibilityPreference(message.PropertyName))
            return;

        _ = ExecuteUIThread(() =>
        {
            LoadPreferences();
            UpdateRowStates();
        });
    }

    private void LoadPreferences()
    {
        _isLoadingPreferences = true;
        try
        {
            IsStartInListEnabled = _preferences.IsAccessibilityStartInListEnabled;
            IsFocusListAfterFolderEnabled = _preferences.IsAccessibilityFocusListAfterFolderEnabled;
            IsKeepFocusAfterRemovalEnabled = _preferences.IsAccessibilityKeepFocusAfterRemovalEnabled;
            IsPaneKeysEnabled = _preferences.IsAccessibilityPaneKeysEnabled;
            IsAnnounceResultsEnabled = _preferences.IsAccessibilityAnnounceResultsEnabled;
            SelectedArrowKeyOptionIndex = _preferences.AccessibilityMailListArrowKeyBehavior == MailListArrowKeyBehavior.MoveFocusOnly ? 1 : 0;
            IsEnterOpensTextEnabled = _preferences.IsAccessibilityEnterOpensMessageTextEnabled;
            IsFewerTabStopsEnabled = _preferences.IsAccessibilityFewerReaderTabStopsEnabled;
        }
        finally
        {
            _isLoadingPreferences = false;
        }
    }

    partial void OnIsStartInListEnabledChanged(bool value) => Save(() => _preferences.IsAccessibilityStartInListEnabled = value);

    partial void OnIsFocusListAfterFolderEnabledChanged(bool value) => Save(() => _preferences.IsAccessibilityFocusListAfterFolderEnabled = value);

    partial void OnIsKeepFocusAfterRemovalEnabledChanged(bool value) => Save(() => _preferences.IsAccessibilityKeepFocusAfterRemovalEnabled = value);

    partial void OnIsPaneKeysEnabledChanged(bool value)
    {
        UpdateRowStates();
        Save(() => _preferences.IsAccessibilityPaneKeysEnabled = value);
    }

    partial void OnIsAnnounceResultsEnabledChanged(bool value) => Save(() => _preferences.IsAccessibilityAnnounceResultsEnabled = value);

    partial void OnSelectedArrowKeyOptionIndexChanged(int value)
    {
        if (value < 0)
            return;

        Save(() => _preferences.AccessibilityMailListArrowKeyBehavior = value == 1 ? MailListArrowKeyBehavior.MoveFocusOnly : MailListArrowKeyBehavior.OpenMessage);
    }

    partial void OnIsEnterOpensTextEnabledChanged(bool value) => Save(() => _preferences.IsAccessibilityEnterOpensMessageTextEnabled = value);

    partial void OnIsFewerTabStopsEnabledChanged(bool value) => Save(() => _preferences.IsAccessibilityFewerReaderTabStopsEnabled = value);

    private void Save(Action write)
    {
        if (_isLoadingPreferences)
            return;

        write();
    }

    private void UpdateRowStates()
    {
        foreach (var row in ShortcutRows)
        {
            row.CanChange = true;
            row.IsActive = IsPaneKeysEnabled;
        }
    }

    private async Task LoadShortcutRowsAsync()
    {
        try
        {
            var stored = await _shortcuts.GetAccessibilityShortcutsAsync();
            await ExecuteUIThread(() =>
            {
                foreach (var row in ShortcutRows)
                {
                    row.Shortcut = stored.FirstOrDefault(shortcut => shortcut.Action == row.Action);
                }

                UpdateRowStates();
            });
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Accessibility mode keys could not be loaded.");
        }
    }

    [RelayCommand]
    private async Task ChangeShortcutAsync(AccessibilityShortcutRowViewModel? row)
    {
        if (row is null)
            return;

        var editable = row.CreateEditableShortcut();
        var result = await _dialogService.ShowKeyboardShortcutDialogAsync(editable);
        if (!result.IsSuccess)
            return;

        try
        {
            var updated = new KeyboardShortcut
            {
                Id = editable.Id,
                Mode = AccessibilityShortcuts.StorageMode,
                Key = result.Key,
                ModifierKeys = result.ModifierKeys,
                Action = row.Action,
                IsEnabled = true,
                CreatedAt = editable.CreatedAt
            };

            if (_shortcuts.IsReservedShortcut(updated.Mode, updated.Key, updated.ModifierKeys) || !_shortcuts.IsShortcutAllowed(updated))
            {
                await _dialogService.ShowMessageAsync(Translator.KeyboardShortcuts_InvalidShortcut, Translator.GeneralTitle_Error, WinoCustomMessageDialogIcon.Error);
                return;
            }

            if (await _shortcuts.IsKeyCombinationInUseAsync(updated.Mode, updated.Key, updated.ModifierKeys, editable.Id == Guid.Empty ? null : editable.Id, row.Action))
            {
                await _dialogService.ShowMessageAsync(Translator.KeyboardShortcuts_ShortcutInUse, Translator.GeneralTitle_Error, WinoCustomMessageDialogIcon.Error);
                return;
            }

            await _shortcuts.SaveKeyboardShortcutAsync(updated);
            await LoadShortcutRowsAsync();
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Accessibility mode key could not be saved.");
            await _dialogService.ShowMessageAsync(Translator.KeyboardShortcuts_FailedToSave, Translator.GeneralTitle_Error, WinoCustomMessageDialogIcon.Error);
        }
    }
}
