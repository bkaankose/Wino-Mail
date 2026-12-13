using System;
using Microsoft.UI.Xaml;

namespace Wino.Mail.WinUI.Views.CommandPalette;

public static class CommandPaletteViewHelpers
{
    /// <summary>Splits a shortcut such as Ctrl+Shift+N into its keys, one keycap each.</summary>
    public static string[] SplitShortcut(string shortcut)
    {
        if (string.IsNullOrWhiteSpace(shortcut))
            return [];

        var parts = shortcut.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length > 1 && parts[^1].Length == 0)
        {
            parts = parts[..^1];
            parts[^1] = "+";
        }

        return Array.FindAll(parts, static part => part.Length > 0);
    }

    public static Visibility ChoiceValueVisibility(bool isChoice, bool isEditingChoice)
        => isChoice && !isEditingChoice ? Visibility.Visible : Visibility.Collapsed;

    public static double RowOpacity(bool isEnabled) => isEnabled ? 1 : 0.5;

    public static double PinButtonOpacity(bool isSelected, bool isPinned) => isSelected || isPinned ? 1 : 0;
}
