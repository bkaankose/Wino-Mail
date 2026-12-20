using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Service for managing keyboard shortcuts for mail operations.
/// </summary>
public interface IKeyboardShortcutService
{
    event EventHandler KeyboardShortcutsChanged;

    IReadOnlyList<KeyboardShortcutSnapshot> EnabledShortcutsSnapshot { get; }

    Task InitializeAsync();

    /// <summary>
    /// Gets all available keyboard shortcuts.
    /// </summary>
    /// <returns>Collection of keyboard shortcuts.</returns>
    Task<IEnumerable<KeyboardShortcut>> GetKeyboardShortcutsAsync();

    /// <summary>
    /// Gets enabled keyboard shortcuts only.
    /// </summary>
    /// <returns>Collection of enabled keyboard shortcuts.</returns>
    Task<IEnumerable<KeyboardShortcut>> GetEnabledKeyboardShortcutsAsync();

    /// <summary>
    /// Creates or updates a keyboard shortcut.
    /// </summary>
    /// <param name="shortcut">The keyboard shortcut to save.</param>
    /// <returns>The saved keyboard shortcut.</returns>
    Task<KeyboardShortcut> SaveKeyboardShortcutAsync(KeyboardShortcut shortcut);

    Task UpdateKeyboardShortcutEnabledAsync(Guid shortcutId, bool isEnabled);

    /// <summary>
    /// Deletes a keyboard shortcut.
    /// </summary>
    /// <param name="shortcutId">The ID of the shortcut to delete.</param>
    Task DeleteKeyboardShortcutAsync(Guid shortcutId);

    /// <summary>
    /// Gets the keyboard shortcut for the given key combination in a specific mode.
    /// </summary>
    /// <param name="mode">The application mode to search within.</param>
    /// <param name="key">The pressed key.</param>
    /// <param name="modifierKeys">The modifier keys pressed.</param>
    /// <returns>The matching shortcut if found, otherwise null.</returns>
    Task<KeyboardShortcut> GetShortcutForKeyAsync(WinoApplicationMode mode, string key, ModifierKeys modifierKeys);

    /// <summary>
    /// Checks if a key combination is already assigned to another shortcut.
    /// </summary>
    /// <param name="mode">The application mode to check within.</param>
    /// <param name="key">The key to check.</param>
    /// <param name="modifierKeys">The modifier keys to check.</param>
    /// <param name="excludeShortcutId">Optional ID to exclude from the check (for updates).</param>
    /// <param name="action">
    /// The action the key is for. An Accessibility mode pane or mode key works in every mode, so it is checked against
    /// every mode.
    /// </param>
    /// <returns>True if the combination is already used, false otherwise.</returns>
    Task<bool> IsKeyCombinationInUseAsync(WinoApplicationMode mode, string key, ModifierKeys modifierKeys, Guid? excludeShortcutId = null,
        KeyboardShortcutAction action = KeyboardShortcutAction.None);

    /// <summary>
    /// The stored keys of the Accessibility page actions, whether or not they are in effect. Other lists leave them out
    /// while "Pane and item keys" is not in effect.
    /// </summary>
    Task<IReadOnlyList<KeyboardShortcut>> GetAccessibilityShortcutsAsync();

    /// <summary>The operating system or UI framework takes this key before the app sees it.</summary>
    bool IsReservedByPlatform(string key, ModifierKeys modifierKeys);

    /// <summary>
    /// Checks if a key combination is reserved by built-in app behavior.
    /// </summary>
    bool IsReservedShortcut(WinoApplicationMode mode, string key, ModifierKeys modifierKeys);

    bool IsShortcutAllowed(KeyboardShortcut shortcut);

    /// <summary>
    /// Creates default keyboard shortcuts for common mail operations.
    /// </summary>
    Task CreateDefaultShortcutsAsync();

    /// <summary>
    /// Resets all shortcuts to defaults.
    /// </summary>
    Task ResetToDefaultShortcutsAsync();
}
