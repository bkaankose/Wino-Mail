#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// The palette's index, ranking and actions. Ranking follows the owner-approved prototype: pins first, then recent
/// items, then suggestions when nothing is typed; with text every match, folders grouped by account, pins +80 and a
/// usage boost that fades with age. The index is rebuilt each time the palette opens.
/// </summary>
public sealed partial class CommandPaletteService : ICommandPaletteService
{
    private readonly IServiceProvider _services;
    private readonly IPreferencesService _preferences;
    private readonly IPlatformCapabilities _capabilities;
    private readonly ICommandPaletteUsageService _usageStore;
    private readonly IKeyboardShortcutService _keyboardShortcuts;
    private readonly IShortcutPlatformService _shortcutPlatform;
    private readonly IMessenger _messenger;
    private readonly ILogger _logger = Log.ForContext<CommandPaletteService>();

    // Read and replaced on the UI thread by the palette; queries take a snapshot of both references.
    private CommandPaletteIndex _index = CommandPaletteIndex.Empty;
    private Dictionary<string, CommandPaletteUsage> _usage = new(StringComparer.Ordinal);

    public CommandPaletteService(
        IServiceProvider services,
        IPreferencesService preferences,
        IPlatformCapabilities capabilities,
        ICommandPaletteUsageService usageStore,
        IKeyboardShortcutService keyboardShortcuts,
        IShortcutPlatformService shortcutPlatform,
        IMessenger messenger)
    {
        _services = services;
        _preferences = preferences;
        _capabilities = capabilities;
        _usageStore = usageStore;
        _keyboardShortcuts = keyboardShortcuts;
        _shortcutPlatform = shortcutPlatform;
        _messenger = messenger;
    }

    public bool IsEnabled => _capabilities.CommandPalette && _preferences.IsCommandPaletteEnabled;

    public HotKeyGesture DefaultGesture => new("O", _shortcutPlatform.PrimaryCommandModifier | ModifierKeys.Shift);

    public HotKeyGesture Gesture
        => string.IsNullOrWhiteSpace(_preferences.CommandPaletteHotKeyKey)
            ? DefaultGesture
            : new HotKeyGesture(_preferences.CommandPaletteHotKeyKey, _preferences.CommandPaletteHotKeyModifiers).Normalize();

    public ICommandPaletteHost? Host { get; set; }

    private bool IsMacStyle => _shortcutPlatform.PrimaryCommandModifier == ModifierKeys.Command;

    public async Task<bool> TogglePinAsync(CommandPaletteRowViewModel row)
    {
        if (row.Entry is not { CanPin: true } entry)
            return true;

        var pin = !row.IsPinned;
        if (!await _usageStore.SetPinnedAsync(entry.Id, entry.Kind, pin).ConfigureAwait(false))
            return false;

        await Dispatcher.ExecuteOnUIThread(() => row.IsPinned = pin).ConfigureAwait(false);
        await ReloadUsageAsync().ConfigureAwait(false);
        return true;
    }

    public async Task MovePinAsync(CommandPaletteRowViewModel row, int delta)
    {
        if (row.Entry is null || !row.IsPinned)
            return;

        await _usageStore.MovePinAsync(row.Entry.Id, delta).ConfigureAwait(false);
        await ReloadUsageAsync().ConfigureAwait(false);
    }

    public async Task ClearHistoryAsync()
    {
        await _usageStore.ClearHistoryAsync().ConfigureAwait(false);
        await ReloadUsageAsync().ConfigureAwait(false);
    }

    public Task<string?> GetShortcutConflictAsync(HotKeyGesture gesture)
    {
        var normalized = gesture.Normalize();
        if (!normalized.IsValid || (normalized.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Command)) == 0)
            return Task.FromResult<string?>(Translator.CommandPaletteSettings_ShortcutNeedsModifier);

        foreach (var mode in ShortcutModes)
        {
            if (_keyboardShortcuts.IsReservedShortcut(mode, normalized.Key, normalized.Modifiers))
                return Task.FromResult<string?>(Translator.CommandPaletteSettings_ShortcutReserved);
        }

        var text = FormatGesture(normalized);
        foreach (var shortcut in _keyboardShortcuts.EnabledShortcutsSnapshot)
        {
            if (SameGesture(normalized, new HotKeyGesture(shortcut.Key, shortcut.ModifierKeys)))
                return Conflict(text, new KeyboardShortcutActionViewModel(shortcut.Mode, shortcut.Action).DisplayName);
        }

        if (_preferences.IsVoiceHotKeyEnabled
            && SameGesture(normalized, new HotKeyGesture(_preferences.VoiceHotKeyKey, _preferences.VoiceHotKeyModifiers)))
            return Conflict(text, Translator.CommandPalette_OwnerAssistantVoice);

        if (_preferences.IsVoiceTextHotKeyEnabled
            && SameGesture(normalized, new HotKeyGesture(_preferences.VoiceTextHotKeyKey, _preferences.VoiceTextHotKeyModifiers)))
            return Conflict(text, Translator.CommandPalette_OwnerAssistantText);

        if (_capabilities.Tray && _preferences.IsCompanionHotKeyEnabled
            && SameGesture(normalized, new HotKeyGesture(_preferences.CompanionHotKeyKey, _preferences.CompanionHotKeyModifiers)))
            return Conflict(text, Translator.CompanionSettings_Title);

        if (Host?.FindPlatformConflict(normalized) is { Length: > 0 } owner)
            return Conflict(text, owner);

        return Task.FromResult<string?>(null);

        static Task<string?> Conflict(string gestureText, string owner)
            => Task.FromResult<string?>(string.Format(Translator.CommandPaletteSettings_ShortcutConflict, gestureText, owner));
    }

    /// <summary>True when <paramref name="key"/> and <paramref name="modifiers"/> are the palette's current shortcut.</summary>
    public bool IsPaletteGesture(string key, ModifierKeys modifiers)
        => IsEnabled && SameGesture(Gesture, new HotKeyGesture(key, modifiers));

    public string FormatGesture(HotKeyGesture gesture)
    {
        var normalized = gesture.Normalize();
        var key = normalized.Key.Length == 1 ? normalized.Key.ToUpperInvariant() : normalized.Key;
        var modifiers = normalized.Modifiers;

        if (IsMacStyle)
        {
            var symbols = string.Empty;
            if (modifiers.HasFlag(ModifierKeys.Control)) symbols += "⌃";
            if (modifiers.HasFlag(ModifierKeys.Alt)) symbols += "⌥";
            if (modifiers.HasFlag(ModifierKeys.Shift)) symbols += "⇧";
            if (modifiers.HasFlag(ModifierKeys.Command)) symbols += "⌘";
            return symbols + key;
        }

        var parts = new List<string>(5);
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        if (modifiers.HasFlag(ModifierKeys.Command)) parts.Add("Cmd");
        parts.Add(key);
        return string.Join('+', parts);
    }

    private static readonly WinoApplicationMode[] ShortcutModes =
    [
        WinoApplicationMode.Mail,
        WinoApplicationMode.Calendar,
        WinoApplicationMode.Contacts,
        WinoApplicationMode.Tasks
    ];

    private static bool SameGesture(HotKeyGesture first, HotKeyGesture second)
    {
        var a = first.Normalize();
        var b = second.Normalize();
        return a.Modifiers == b.Modifiers && string.Equals(a.Key, b.Key, StringComparison.OrdinalIgnoreCase);
    }

    private async Task ReloadUsageAsync()
    {
        try
        {
            var rows = await _usageStore.GetAllAsync().ConfigureAwait(false);
            _usage = rows.ToDictionary(row => row.CommandId, StringComparer.Ordinal);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the command palette history.");
        }
    }

    private async Task RecordUseAsync(CommandPaletteEntry entry)
    {
        if (!entry.CanPin)
            return;

        try
        {
            await _usageStore.RecordUseAsync(entry.Id, entry.Kind).ConfigureAwait(false);
            await ReloadUsageAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not record a command palette use.");
        }
    }

    private T? Optional<T>() where T : class => _services.GetService<T>();
}
