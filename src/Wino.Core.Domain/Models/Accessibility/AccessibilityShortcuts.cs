using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accessibility;

/// <summary>
/// The keyboard actions of the Accessibility page's "Pane and item keys". They are stored once under
/// <see cref="StorageMode"/>; the pane and mode actions work in every mode, the message actions in Mail only.
/// </summary>
public static class AccessibilityShortcuts
{
    public const WinoApplicationMode StorageMode = WinoApplicationMode.Mail;

    public const string OemCommaKey = "188";
    public const string OemPeriodKey = "190";

    public static readonly KeyboardShortcutAction[] Actions =
    [
        KeyboardShortcutAction.NextPane,
        KeyboardShortcutAction.PreviousPane,
        KeyboardShortcutAction.GoToNavigationPane,
        KeyboardShortcutAction.GoToList,
        KeyboardShortcutAction.GoToOpenItem,
        KeyboardShortcutAction.SwitchToMail,
        KeyboardShortcutAction.SwitchToCalendar,
        KeyboardShortcutAction.SwitchToContacts,
        KeyboardShortcutAction.SwitchToToDo,
        KeyboardShortcutAction.NextMessage,
        KeyboardShortcutAction.PreviousMessage
    ];

    public static bool IsAccessibilityAction(KeyboardShortcutAction action)
        => action is >= KeyboardShortcutAction.NextPane and <= KeyboardShortcutAction.PreviousMessage;

    /// <summary>The five pane actions, which also work while writing a message.</summary>
    public static bool IsPaneAction(KeyboardShortcutAction action)
        => action is >= KeyboardShortcutAction.NextPane and <= KeyboardShortcutAction.GoToOpenItem;

    public static bool IsModeSwitchAction(KeyboardShortcutAction action)
        => action is >= KeyboardShortcutAction.SwitchToMail and <= KeyboardShortcutAction.SwitchToToDo;

    public static bool IsMessageAction(KeyboardShortcutAction action)
        => action is KeyboardShortcutAction.NextMessage or KeyboardShortcutAction.PreviousMessage;

    /// <summary>Registered in every mode, not only in the mode the row is stored under.</summary>
    public static bool IsModeIndependent(KeyboardShortcutAction action)
        => IsPaneAction(action) || IsModeSwitchAction(action);

    public static WinoApplicationMode? GetTargetMode(KeyboardShortcutAction action) => action switch
    {
        KeyboardShortcutAction.SwitchToMail => WinoApplicationMode.Mail,
        KeyboardShortcutAction.SwitchToCalendar => WinoApplicationMode.Calendar,
        KeyboardShortcutAction.SwitchToContacts => WinoApplicationMode.Contacts,
        KeyboardShortcutAction.SwitchToToDo => WinoApplicationMode.Tasks,
        _ => null
    };

    /// <summary>The default key of an action; null for the actions that are not assigned by default.</summary>
    public static (string Key, ModifierKeys Modifiers)? GetDefaultKey(KeyboardShortcutAction action, ModifierKeys primaryCommandModifier) => action switch
    {
        KeyboardShortcutAction.NextPane => ("F6", ModifierKeys.None),
        KeyboardShortcutAction.PreviousPane => ("F6", ModifierKeys.Shift),
        KeyboardShortcutAction.SwitchToMail => ("NUMBER1", primaryCommandModifier),
        KeyboardShortcutAction.SwitchToCalendar => ("NUMBER2", primaryCommandModifier),
        KeyboardShortcutAction.SwitchToContacts => ("NUMBER3", primaryCommandModifier),
        KeyboardShortcutAction.SwitchToToDo => ("NUMBER4", primaryCommandModifier),
        KeyboardShortcutAction.NextMessage => (OemPeriodKey, primaryCommandModifier),
        KeyboardShortcutAction.PreviousMessage => (OemCommaKey, primaryCommandModifier),
        _ => null
    };

    /// <summary>The text a stored key is shown with: the punctuation keys have no name of their own.</summary>
    public static string GetKeyDisplayText(string? key) => key?.Trim().ToUpperInvariant() switch
    {
        OemCommaKey => ",",
        OemPeriodKey => ".",
        "NUMBER0" or "NUMBER1" or "NUMBER2" or "NUMBER3" or "NUMBER4" or "NUMBER5" or "NUMBER6" or "NUMBER7" or "NUMBER8" or "NUMBER9" => key!.Trim()[^1].ToString(),
        _ => key ?? string.Empty
    };

    public static string GetDisplayText(string? key, ModifierKeys modifierKeys)
    {
        var modifierText = string.Empty;
        if (modifierKeys.HasFlag(ModifierKeys.Control))
            modifierText += "Ctrl+";
        if (modifierKeys.HasFlag(ModifierKeys.Alt))
            modifierText += "Alt+";
        if (modifierKeys.HasFlag(ModifierKeys.Shift))
            modifierText += "Shift+";
        if (modifierKeys.HasFlag(ModifierKeys.Windows))
            modifierText += "Win+";
        if (modifierKeys.HasFlag(ModifierKeys.Command))
            modifierText += "Cmd+";

        return modifierText + GetKeyDisplayText(key);
    }

    public static string GetDisplayText(KeyboardShortcut shortcut) => GetDisplayText(shortcut.Key, shortcut.ModifierKeys);
}
