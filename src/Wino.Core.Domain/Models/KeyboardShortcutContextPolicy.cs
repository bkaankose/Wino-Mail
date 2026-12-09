using System;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Core.Domain.Models;

public static class KeyboardShortcutContextPolicy
{
    public static bool CanExecute(
        KeyboardShortcutAction action,
        string key,
        ModifierKeys modifierKeys,
        KeyboardShortcutInputContext inputContext,
        bool isTextInput)
    {
        var isPaneAction = AccessibilityShortcuts.IsPaneAction(action);

        if (inputContext is KeyboardShortcutInputContext.Compose or KeyboardShortcutInputContext.PopOutCompose)
        {
            if (action == KeyboardShortcutAction.Send)
                return true;

            if (!isPaneAction)
                return false;
        }

        if (!isTextInput)
            return true;

        // A function key never types text, so a pane key on one works in every text field.
        if (isPaneAction && modifierKeys is (ModifierKeys.None or ModifierKeys.Shift) && IsFunctionKey(key))
            return true;

        if (action == KeyboardShortcutAction.Delete || modifierKeys == ModifierKeys.None)
            return false;

        if (!modifierKeys.HasFlag(ModifierKeys.Control) && !modifierKeys.HasFlag(ModifierKeys.Command))
            return true;

        return key.ToUpperInvariant() is not ("A" or "B" or "C" or "F" or "I" or "K" or "S" or "U" or "V" or "X" or "Y" or "Z");
    }

    private static bool IsFunctionKey(string key)
        => key is { Length: >= 2 and <= 3 } &&
           (key[0] is 'F' or 'f') &&
           int.TryParse(key.AsSpan(1), out var number) &&
           number is >= 1 and <= 24;
}
