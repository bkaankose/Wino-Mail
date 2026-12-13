#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// Settings › General › Command palette: whether the palette opens with its shortcut, the shortcut itself (checked
/// against every other Wino shortcut before it is saved), and clearing the palette's history.
/// </summary>
public partial class CommandPaletteSettingsPageViewModel : CoreBaseViewModel
{
    private readonly IPreferencesService _preferences;
    private readonly ICommandPaletteService _palette;

    public CommandPaletteSettingsPageViewModel(IMessenger messenger, IPreferencesService preferences, ICommandPaletteService palette) : base(messenger)
    {
        _preferences = preferences;
        _palette = palette;
    }

    public bool IsEnabled
    {
        get => _preferences.IsCommandPaletteEnabled;
        set
        {
            if (_preferences.IsCommandPaletteEnabled == value)
                return;

            _preferences.IsCommandPaletteEnabled = value;
            OnPropertyChanged();
        }
    }

    public HotKeyGesture Gesture => _palette.Gesture;

    /// <summary>The shortcut as the platform writes it, such as Ctrl+Shift+O or ⇧⌘O.</summary>
    public string GestureText => _palette.FormatGesture(Gesture);

    public HotKeyGesture DefaultGesture => _palette.DefaultGesture;

    public string DefaultGestureText => _palette.FormatGesture(DefaultGesture);

    public bool IsDefaultGesture => Gesture == DefaultGesture;

    /// <summary>Why the last recorded shortcut was refused; empty when it was accepted.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasShortcutError))]
    public partial string ShortcutError { get; private set; } = string.Empty;

    public bool HasShortcutError => ShortcutError.Length > 0;

    /// <summary>Shown after the history was cleared.</summary>
    [ObservableProperty]
    public partial string HistoryStatus { get; private set; } = string.Empty;

    /// <summary>Saves <paramref name="gesture"/> as the palette shortcut. False, with <see cref="ShortcutError"/> set, when another command uses it.</summary>
    public async Task<bool> TrySetGestureAsync(HotKeyGesture gesture)
    {
        var normalized = gesture.Normalize();
        if (normalized.Modifiers == Gesture.Modifiers && string.Equals(normalized.Key, Gesture.Key, StringComparison.OrdinalIgnoreCase))
        {
            ShortcutError = string.Empty;
            return true;
        }

        if (await _palette.GetShortcutConflictAsync(normalized) is { } conflict)
        {
            ShortcutError = conflict;
            return false;
        }

        Save(normalized);
        return true;
    }

    /// <summary>Clears a shown error, for example when the user cancels recording.</summary>
    public void ClearShortcutError() => ShortcutError = string.Empty;

    [RelayCommand]
    private void ResetShortcut() => Save(DefaultGesture);

    [RelayCommand]
    private async Task ClearHistoryAsync()
    {
        try
        {
            await _palette.ClearHistoryAsync();
            HistoryStatus = Translator.CommandPaletteSettings_HistoryCleared;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not clear the command palette history.");
        }
    }

    private void Save(HotKeyGesture gesture)
    {
        var isDefault = gesture.Modifiers == DefaultGesture.Modifiers
            && string.Equals(gesture.Key, DefaultGesture.Key, StringComparison.OrdinalIgnoreCase);

        _preferences.CommandPaletteHotKeyModifiers = isDefault ? Core.Domain.Enums.ModifierKeys.None : gesture.Modifiers;
        _preferences.CommandPaletteHotKeyKey = isDefault ? string.Empty : gesture.Key;

        ShortcutError = string.Empty;
        OnPropertyChanged(nameof(Gesture));
        OnPropertyChanged(nameof(GestureText));
        OnPropertyChanged(nameof(IsDefaultGesture));
    }
}
