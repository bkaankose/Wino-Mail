using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Interfaces;

public interface IShortcutPlatformService
{
    ModifierKeys PrimaryCommandModifier { get; }
    bool IsShiftKeyPressed();

    /// <summary>
    /// The operating system or UI framework takes this key before the app sees it, so no shortcut may use it.
    /// </summary>
    bool IsReservedByPlatform(string key, ModifierKeys modifierKeys) => false;

    /// <summary>
    /// The platform's own default key for an Accessibility mode action, when the shared default clashes with a
    /// platform convention; null keeps the shared default.
    /// </summary>
    (string Key, ModifierKeys Modifiers)? GetAccessibilityDefaultKey(KeyboardShortcutAction action) => null;
}
