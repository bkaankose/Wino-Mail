using CommunityToolkit.Mvvm.Messaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Services;

/// <summary>
/// Owns persisted shortcuts and publishes an immutable enabled snapshot for input routing.
/// </summary>
public sealed class KeyboardShortcutService : BaseDatabaseService, IKeyboardShortcutService
{
    private static readonly WinoApplicationMode[] SupportedModes =
    [
        WinoApplicationMode.Mail,
        WinoApplicationMode.Calendar,
        WinoApplicationMode.Contacts,
        WinoApplicationMode.Tasks
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<KeyboardShortcutSnapshot> _enabledShortcutsSnapshot = Array.Empty<KeyboardShortcutSnapshot>();
    private bool _isInitialized;
    private readonly ModifierKeys _primaryCommandModifier;
    private readonly AccessibilityBehavior _accessibility;
    private readonly IShortcutPlatformService _shortcutPlatformService;

    public KeyboardShortcutService(
        IDatabaseService databaseService,
        IMessenger messenger,
        IShortcutPlatformService shortcutPlatformService,
        IPreferencesService preferencesService,
        AccessibilityBehavior accessibility) : base(databaseService, messenger)
    {
        ArgumentNullException.ThrowIfNull(shortcutPlatformService);
        ArgumentNullException.ThrowIfNull(preferencesService);
        ArgumentNullException.ThrowIfNull(accessibility);
        _primaryCommandModifier = shortcutPlatformService.PrimaryCommandModifier;
        if (_primaryCommandModifier is not (ModifierKeys.Control or ModifierKeys.Command))
            throw new ArgumentException("The platform must specify a primary command modifier.", nameof(shortcutPlatformService));

        _accessibility = accessibility;
        _shortcutPlatformService = shortcutPlatformService;

        // A restore or the settings page can turn the keys on or off at any time.
        preferencesService.PreferenceChanged += PreferencesServiceChanged;
    }

    public event EventHandler KeyboardShortcutsChanged;

    public IReadOnlyList<KeyboardShortcutSnapshot> EnabledShortcutsSnapshot
        => Volatile.Read(ref _enabledShortcutsSnapshot);

    public async Task InitializeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            if (_isInitialized)
                return;

            await RepairAndSeedAsync().ConfigureAwait(false);
            if (_accessibility.PaneAndItemKeys)
                await SeedAccessibilityShortcutsCoreAsync().ConfigureAwait(false);
            await RefreshSnapshotCoreAsync().ConfigureAwait(false);
            _isInitialized = true;
        }
        finally
        {
            _gate.Release();
        }

        KeyboardShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<IEnumerable<KeyboardShortcut>> GetKeyboardShortcutsAsync()
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        var shortcuts = await Connection.QueryAsync<KeyboardShortcut>(
            "SELECT * FROM KeyboardShortcut ORDER BY Mode, Action").ConfigureAwait(false);

        return _accessibility.PaneAndItemKeys
            ? shortcuts
            : shortcuts.Where(shortcut => !AccessibilityShortcuts.IsAccessibilityAction(shortcut.Action)).ToList();
    }

    public async Task<IReadOnlyList<KeyboardShortcut>> GetAccessibilityShortcutsAsync()
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        var shortcuts = await Connection.QueryAsync<KeyboardShortcut>(
            "SELECT * FROM KeyboardShortcut ORDER BY Mode, Action").ConfigureAwait(false);

        return shortcuts.Where(shortcut => AccessibilityShortcuts.IsAccessibilityAction(shortcut.Action)).ToList();
    }

    public async Task<IEnumerable<KeyboardShortcut>> GetEnabledKeyboardShortcutsAsync()
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        return EnabledShortcutsSnapshot.Select(ToEntity).ToList();
    }

    public async Task<KeyboardShortcut> SaveKeyboardShortcutAsync(KeyboardShortcut shortcut)
    {
        ArgumentNullException.ThrowIfNull(shortcut);

        shortcut.Key = NormalizeKey(shortcut.Key);
        shortcut.ModifierKeys &= ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows | ModifierKeys.Command;

        if (!IsShortcutAllowed(shortcut))
            throw new InvalidOperationException("Shortcut is reserved or unsafe for this action.");

        await EnsureInitializedAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            var accessibilityKeysInEffect = _accessibility.PaneAndItemKeys;
            await Connection.RunInTransactionAsync(transaction =>
            {
                var sameKey = transaction.Query<KeyboardShortcut>(
                        "SELECT * FROM KeyboardShortcut WHERE Key = ? COLLATE NOCASE AND ModifierKeys = ? AND Id != ?",
                        shortcut.Key,
                        (int)shortcut.ModifierKeys,
                        shortcut.Id);

                // A key the user gives another action wins over an Accessibility key that is not in effect: that row
                // becomes unassigned instead of blocking the save.
                if (!accessibilityKeysInEffect && !AccessibilityShortcuts.IsAccessibilityAction(shortcut.Action))
                {
                    foreach (var hidden in sameKey.Where(item => item.Mode == shortcut.Mode && AccessibilityShortcuts.IsAccessibilityAction(item.Action)).ToList())
                    {
                        transaction.Delete<KeyboardShortcut>(hidden.Id);
                        sameKey.Remove(hidden);
                    }
                }

                if (sameKey.Any(item => Conflicts(shortcut.Mode, shortcut.Action, item, accessibilityKeysInEffect)))
                    throw new InvalidOperationException("This key combination is already assigned in the selected mode.");

                var stored = shortcut.Id == Guid.Empty ? null : transaction.Find<KeyboardShortcut>(shortcut.Id);
                if (stored is null)
                {
                    if (shortcut.Id == Guid.Empty)
                        shortcut.Id = Guid.NewGuid();
                    shortcut.CreatedAt = DateTime.UtcNow;
                    transaction.Insert(shortcut, typeof(KeyboardShortcut));
                }
                else
                {
                    transaction.Update(shortcut, typeof(KeyboardShortcut));
                }
            }).ConfigureAwait(false);

            await RefreshSnapshotCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        KeyboardShortcutsChanged?.Invoke(this, EventArgs.Empty);
        return shortcut;
    }

    public async Task UpdateKeyboardShortcutEnabledAsync(Guid shortcutId, bool isEnabled)
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            await Connection.ExecuteAsync(
                $"UPDATE {nameof(KeyboardShortcut)} SET {nameof(KeyboardShortcut.IsEnabled)} = ? WHERE {nameof(KeyboardShortcut.Id)} = ?",
                isEnabled,
                shortcutId).ConfigureAwait(false);
            await RefreshSnapshotCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        KeyboardShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task DeleteKeyboardShortcutAsync(Guid shortcutId)
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            await Connection.ExecuteAsync(
                $"DELETE FROM {nameof(KeyboardShortcut)} WHERE {nameof(KeyboardShortcut.Id)} = ?",
                shortcutId).ConfigureAwait(false);
            await RefreshSnapshotCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        KeyboardShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<KeyboardShortcut> GetShortcutForKeyAsync(
        WinoApplicationMode mode,
        string key,
        ModifierKeys modifierKeys)
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        var normalizedKey = NormalizeKey(key);

        var snapshot = EnabledShortcutsSnapshot.FirstOrDefault(shortcut =>
            shortcut.Mode == mode &&
            shortcut.ModifierKeys == modifierKeys &&
            string.Equals(shortcut.Key, normalizedKey, StringComparison.Ordinal));
        return snapshot is null ? null : ToEntity(snapshot);
    }

    public async Task<bool> IsKeyCombinationInUseAsync(
        WinoApplicationMode mode,
        string key,
        ModifierKeys modifierKeys,
        Guid? excludeShortcutId = null,
        KeyboardShortcutAction action = KeyboardShortcutAction.None)
    {
        if (IsReservedShortcut(mode, key, modifierKeys))
            return true;

        await EnsureInitializedAsync().ConfigureAwait(false);
        var normalizedKey = NormalizeKey(key);
        var shortcuts = await Connection.QueryAsync<KeyboardShortcut>(
            "SELECT * FROM KeyboardShortcut WHERE Key = ? COLLATE NOCASE AND ModifierKeys = ?",
            normalizedKey,
            (int)modifierKeys).ConfigureAwait(false);

        var accessibilityKeysInEffect = _accessibility.PaneAndItemKeys;
        return shortcuts.Any(shortcut => shortcut.Id != excludeShortcutId &&
                                         Conflicts(mode, action, shortcut, accessibilityKeysInEffect));
    }

    /// <summary>
    /// Whether a stored row holds the key a candidate wants. Rows of one mode only meet rows of the same mode, but a pane
    /// or mode key of Accessibility mode is registered in every mode, so it meets every row. A hidden Accessibility key
    /// (the keys are not in effect) blocks only another Accessibility key.
    /// </summary>
    private static bool Conflicts(WinoApplicationMode candidateMode, KeyboardShortcutAction candidateAction, KeyboardShortcut stored, bool accessibilityKeysInEffect)
    {
        if (AccessibilityShortcuts.IsAccessibilityAction(stored.Action) && !accessibilityKeysInEffect &&
            !AccessibilityShortcuts.IsAccessibilityAction(candidateAction))
            return false;

        if (AccessibilityShortcuts.IsModeIndependent(candidateAction) || AccessibilityShortcuts.IsModeIndependent(stored.Action))
            return true;

        var candidateStorageMode = AccessibilityShortcuts.IsAccessibilityAction(candidateAction) ? AccessibilityShortcuts.StorageMode : candidateMode;
        return stored.Mode == candidateStorageMode;
    }

    public bool IsReservedByPlatform(string key, ModifierKeys modifierKeys)
        => _shortcutPlatformService.IsReservedByPlatform(NormalizeKey(key), modifierKeys);

    public bool IsReservedShortcut(WinoApplicationMode mode, string key, ModifierKeys modifierKeys)
    {
        if (modifierKeys.HasFlag(ModifierKeys.Windows) || IsReservedByPlatform(key, modifierKeys))
            return true;

        return mode == WinoApplicationMode.Mail &&
               (modifierKeys == ModifierKeys.Control || modifierKeys == ModifierKeys.Command) &&
               string.Equals(NormalizeKey(key), "Z", StringComparison.Ordinal);
    }

    public bool IsShortcutAllowed(KeyboardShortcut shortcut)
    {
        if (shortcut is null || string.IsNullOrWhiteSpace(NormalizeKey(shortcut.Key)) ||
            IsReservedShortcut(shortcut.Mode, shortcut.Key, shortcut.ModifierKeys))
        {
            return false;
        }

        if (!IsActionAvailableInMode(shortcut.Mode, shortcut.Action))
            return false;

        if (AccessibilityShortcuts.IsAccessibilityAction(shortcut.Action))
            return true;

        if (shortcut.Action != KeyboardShortcutAction.Send)
            return true;

        var key = NormalizeKey(shortcut.Key);
        if (!shortcut.ModifierKeys.HasFlag(ModifierKeys.Control) && !shortcut.ModifierKeys.HasFlag(ModifierKeys.Command))
            return false;

        return key is not ("A" or "B" or "C" or "F" or "I" or "K" or "N" or "O" or "P" or "R" or "S" or "U" or "V" or "W" or "X" or "Y" or "Z" or
            "BACK" or "BACKSPACE" or "DELETE" or "DOWN" or "END" or "ESCAPE" or "HOME" or
            "LEFT" or "PAGEDOWN" or "PAGEUP" or "RIGHT" or "TAB" or "UP");
    }

    public async Task CreateDefaultShortcutsAsync()
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
    }

    public async Task ResetToDefaultShortcutsAsync()
    {
        await EnsureInitializedAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);

        try
        {
            var defaults = GetDefaultShortcuts();
            await Connection.RunInTransactionAsync(transaction =>
            {
                transaction.DeleteAll<KeyboardShortcut>();
                transaction.InsertAll(defaults, typeof(KeyboardShortcut));
            }).ConfigureAwait(false);
            if (_accessibility.PaneAndItemKeys)
                await SeedAccessibilityShortcutsCoreAsync().ConfigureAwait(false);
            await RefreshSnapshotCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        KeyboardShortcutsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task EnsureInitializedAsync()
    {
        if (!_isInitialized)
            await InitializeAsync().ConfigureAwait(false);
    }

    private async Task RepairAndSeedAsync()
    {
        await Connection.RunInTransactionAsync(transaction =>
        {
            var existing = transaction.Table<KeyboardShortcut>().ToList();
            var repaired = existing.Select(Clone).ToList();
            var changed = false;

            foreach (var shortcut in repaired)
            {
                var normalizedKey = NormalizeKey(shortcut.Key);
                if (!string.Equals(shortcut.Key, normalizedKey, StringComparison.Ordinal))
                {
                    shortcut.Key = normalizedKey;
                    changed = true;
                }
            }

            var mailShortcuts = repaired.Where(item => item.Mode == WinoApplicationMode.Mail).ToList();
            if (_primaryCommandModifier == ModifierKeys.Control && IsExactLegacyGeneratedSet(mailShortcuts))
            {
                repaired.RemoveAll(item => item.Mode == WinoApplicationMode.Mail);
                repaired.AddRange(GetDefaultShortcuts(WinoApplicationMode.Mail));
                changed = true;
            }

            foreach (var mode in SupportedModes)
            {
                if (repaired.Any(item => item.Mode == mode))
                    continue;

                repaired.AddRange(GetDefaultShortcuts(mode));
                changed = true;
            }

            var deduplicated = repaired
                .GroupBy(item => (item.Mode, item.Key, item.ModifierKeys))
                .Select(group => group
                    .OrderByDescending(item => item.IsEnabled)
                    .ThenBy(item => item.CreatedAt)
                    .ThenBy(item => item.Id)
                    .First())
                .ToList();

            changed |= deduplicated.Count != repaired.Count;

            if (changed)
            {
                transaction.DeleteAll<KeyboardShortcut>();
                transaction.InsertAll(deduplicated, typeof(KeyboardShortcut));
            }

            transaction.Execute(
                "CREATE UNIQUE INDEX IF NOT EXISTS IX_KeyboardShortcut_Mode_Key_Modifiers " +
                "ON KeyboardShortcut (Mode, Key COLLATE NOCASE, ModifierKeys)");
        }).ConfigureAwait(false);
    }

    private void PreferencesServiceChanged(object sender, string propertyName)
    {
        if (!_isInitialized || !AccessibilityBehavior.IsAccessibilityPreference(propertyName))
            return;

        _ = ApplyAccessibilityKeysAsync();
    }

    private async Task ApplyAccessibilityKeysAsync()
    {
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);

            try
            {
                if (_accessibility.PaneAndItemKeys)
                    await SeedAccessibilityShortcutsCoreAsync().ConfigureAwait(false);

                await RefreshSnapshotCoreAsync().ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }

            KeyboardShortcutsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Accessibility mode keys could not be applied.");
        }
    }

    /// <summary>
    /// Adds the default Accessibility mode keys the first time they come into effect. A key the user already uses for
    /// something else wins: that action stays unassigned. Once any Accessibility row exists nothing is added again, so a
    /// key the user removed stays removed.
    /// </summary>
    private Task SeedAccessibilityShortcutsCoreAsync()
        => Connection.RunInTransactionAsync(transaction =>
        {
            var existing = transaction.Table<KeyboardShortcut>().ToList();
            if (existing.Any(item => AccessibilityShortcuts.IsAccessibilityAction(item.Action)))
                return;

            var seeded = new List<KeyboardShortcut>();
            foreach (var action in AccessibilityShortcuts.Actions)
            {
                if ((_shortcutPlatformService.GetAccessibilityDefaultKey(action) ?? AccessibilityShortcuts.GetDefaultKey(action, _primaryCommandModifier)) is not { } defaultKey ||
                    IsReservedByPlatform(defaultKey.Key, defaultKey.Modifiers))
                    continue;

                var isTaken = existing.Concat(seeded).Any(item =>
                    string.Equals(NormalizeKey(item.Key), defaultKey.Key, StringComparison.Ordinal) &&
                    item.ModifierKeys == defaultKey.Modifiers &&
                    (AccessibilityShortcuts.IsModeIndependent(action) || item.Mode == AccessibilityShortcuts.StorageMode));
                if (isTaken)
                    continue;

                seeded.Add(CreateDefault(AccessibilityShortcuts.StorageMode, defaultKey.Key, defaultKey.Modifiers, action));
            }

            if (seeded.Count > 0)
                transaction.InsertAll(seeded, typeof(KeyboardShortcut));
        });

    private async Task RefreshSnapshotCoreAsync()
    {
        var enabled = await Connection.QueryAsync<KeyboardShortcut>(
            "SELECT * FROM KeyboardShortcut WHERE IsEnabled = ? ORDER BY Mode, Action",
            true).ConfigureAwait(false);
        var accessibilityKeysInEffect = _accessibility.PaneAndItemKeys;
        var immutable = new ReadOnlyCollection<KeyboardShortcutSnapshot>(enabled
            .Where(shortcut => accessibilityKeysInEffect || !AccessibilityShortcuts.IsAccessibilityAction(shortcut.Action))
            .Where(shortcut => !IsReservedByPlatform(shortcut.Key, shortcut.ModifierKeys))
            .Select(shortcut => new KeyboardShortcutSnapshot(
                shortcut.Id,
                shortcut.Mode,
                shortcut.Key,
                shortcut.ModifierKeys,
                shortcut.Action,
                shortcut.CreatedAt))
            .ToList());
        Volatile.Write(ref _enabledShortcutsSnapshot, immutable);
    }

    private static bool IsActionAvailableInMode(WinoApplicationMode mode, KeyboardShortcutAction action)
        => mode switch
        {
            WinoApplicationMode.Mail => action is KeyboardShortcutAction.NewMail or
                KeyboardShortcutAction.ToggleReadUnread or KeyboardShortcutAction.ToggleFlag or
                KeyboardShortcutAction.ToggleArchive or KeyboardShortcutAction.Delete or
                KeyboardShortcutAction.Move or KeyboardShortcutAction.Reply or
                KeyboardShortcutAction.ReplyAll or KeyboardShortcutAction.Forward or
                KeyboardShortcutAction.Send or KeyboardShortcutAction.CreateTaskFromMail ||
                AccessibilityShortcuts.IsAccessibilityAction(action),
            WinoApplicationMode.Calendar => action is KeyboardShortcutAction.NewEvent or KeyboardShortcutAction.Delete,
            WinoApplicationMode.Contacts => action is KeyboardShortcutAction.NewContact or KeyboardShortcutAction.Delete,
            WinoApplicationMode.Tasks => action is KeyboardShortcutAction.NewTask or KeyboardShortcutAction.Delete,
            _ => false
        };

    private static string NormalizeKey(string key)
    {
        var normalized = key?.Trim().ToUpperInvariant() ?? string.Empty;
        return normalized switch
        {
            "DEL" => "DELETE",
            "RETURN" => "ENTER",
            "ESC" => "ESCAPE",
            "SPACEBAR" => "SPACE",
            _ => normalized
        };
    }

    private static bool IsExactLegacyGeneratedSet(IReadOnlyCollection<KeyboardShortcut> shortcuts)
    {
        if (shortcuts.Count is not (8 or 9) || shortcuts.Any(shortcut => !shortcut.IsEnabled))
            return false;

        var legacy = new HashSet<(string Key, ModifierKeys Modifiers, KeyboardShortcutAction Action)>
        {
            ("DELETE", ModifierKeys.None, KeyboardShortcutAction.Delete),
            ("N", ModifierKeys.Control, KeyboardShortcutAction.NewMail),
            ("A", ModifierKeys.Control, KeyboardShortcutAction.ToggleArchive),
            ("R", ModifierKeys.Control, KeyboardShortcutAction.ToggleReadUnread),
            ("F", ModifierKeys.Control, KeyboardShortcutAction.ToggleFlag),
            ("M", ModifierKeys.Control, KeyboardShortcutAction.Move),
            ("R", ModifierKeys.Control | ModifierKeys.Shift, KeyboardShortcutAction.ReplyAll),
            ("ENTER", ModifierKeys.Control, KeyboardShortcutAction.Send)
        };

        if (shortcuts.Count == 9)
            legacy.Add(("R", ModifierKeys.Control, KeyboardShortcutAction.Reply));

        return shortcuts.All(item => legacy.Contains((NormalizeKey(item.Key), item.ModifierKeys, item.Action)));
    }

    private List<KeyboardShortcut> GetDefaultShortcuts()
        => SupportedModes.SelectMany(GetDefaultShortcuts).ToList();

    private IEnumerable<KeyboardShortcut> GetDefaultShortcuts(WinoApplicationMode mode)
        => mode switch
        {
            WinoApplicationMode.Mail =>
            (KeyboardShortcut[])[
                CreateDefault(mode, "N", _primaryCommandModifier, KeyboardShortcutAction.NewMail),
                CreateDefault(mode, "A", _primaryCommandModifier | ModifierKeys.Shift, KeyboardShortcutAction.ToggleArchive),
                CreateDefault(mode, "U", _primaryCommandModifier, KeyboardShortcutAction.ToggleReadUnread),
                CreateDefault(mode, "G", _primaryCommandModifier | ModifierKeys.Shift, KeyboardShortcutAction.ToggleFlag),
                CreateDefault(mode, "V", _primaryCommandModifier | ModifierKeys.Shift, KeyboardShortcutAction.Move),
                CreateDefault(mode, "R", _primaryCommandModifier, KeyboardShortcutAction.Reply),
                CreateDefault(mode, "R", _primaryCommandModifier | ModifierKeys.Shift, KeyboardShortcutAction.ReplyAll),
                CreateDefault(mode, "ENTER", _primaryCommandModifier, KeyboardShortcutAction.Send),
                CreateDefault(mode, "T", _primaryCommandModifier | ModifierKeys.Shift, KeyboardShortcutAction.CreateTaskFromMail),
                CreateDefault(mode, "DELETE", ModifierKeys.None, KeyboardShortcutAction.Delete)
            ],
            WinoApplicationMode.Calendar =>
            (KeyboardShortcut[])[
                CreateDefault(mode, "N", _primaryCommandModifier, KeyboardShortcutAction.NewEvent),
                CreateDefault(mode, "DELETE", ModifierKeys.None, KeyboardShortcutAction.Delete)
            ],
            WinoApplicationMode.Contacts =>
            (KeyboardShortcut[])[
                CreateDefault(mode, "N", _primaryCommandModifier, KeyboardShortcutAction.NewContact),
                CreateDefault(mode, "DELETE", ModifierKeys.None, KeyboardShortcutAction.Delete)
            ],
            WinoApplicationMode.Tasks =>
            (KeyboardShortcut[])[
                CreateDefault(mode, "N", _primaryCommandModifier, KeyboardShortcutAction.NewTask),
                CreateDefault(mode, "DELETE", ModifierKeys.None, KeyboardShortcutAction.Delete)
            ],
            _ => Array.Empty<KeyboardShortcut>()
        };

    private static KeyboardShortcut CreateDefault(
        WinoApplicationMode mode,
        string key,
        ModifierKeys modifierKeys,
        KeyboardShortcutAction action)
        => new()
        {
            Id = Guid.NewGuid(),
            Mode = mode,
            Key = key,
            ModifierKeys = modifierKeys,
            Action = action,
            IsEnabled = true,
            CreatedAt = DateTime.UtcNow
        };

    private static KeyboardShortcut Clone(KeyboardShortcut shortcut)
        => new()
        {
            Id = shortcut.Id,
            Mode = shortcut.Mode,
            Key = shortcut.Key,
            ModifierKeys = shortcut.ModifierKeys,
            Action = shortcut.Action,
            IsEnabled = shortcut.IsEnabled,
            CreatedAt = shortcut.CreatedAt
        };

    private static KeyboardShortcut ToEntity(KeyboardShortcutSnapshot shortcut)
        => new()
        {
            Id = shortcut.Id,
            Mode = shortcut.Mode,
            Key = shortcut.Key,
            ModifierKeys = shortcut.ModifierKeys,
            Action = shortcut.Action,
            IsEnabled = true,
            CreatedAt = shortcut.CreatedAt
        };
}
