using AppKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accessibility;

namespace Wino.Platform.MacOS.Services;

public sealed class MacShortcutPlatformService : IShortcutPlatformService
{
    // Windows VirtualKey numbers of the bracket keys (OEM_4 and OEM_6), the names the shortcut table stores.
    private const string LeftBracketKey = "219";
    private const string RightBracketKey = "221";

    public ModifierKeys PrimaryCommandModifier => ModifierKeys.Command;
    public bool IsShiftKeyPressed() => (NSEvent.CurrentModifierFlags & NSEventModifierMask.ShiftKeyMask) != 0;

    /// <summary>⌘, opens Settings in every Mac app; the app menu owns it before a shortcut could see it.</summary>
    public bool IsReservedByPlatform(string key, ModifierKeys modifierKeys)
        => modifierKeys == ModifierKeys.Command && key == AccessibilityShortcuts.OemCommaKey;

    /// <summary>
    /// The shared ⌘. and ⌘, pair does not suit the Mac: ⌘, is Settings and ⌘. cancels in dialogs and sheets. Next and
    /// Previous message use ⌃] and ⌃[, the pair Outlook for Mac uses for the same commands.
    /// </summary>
    public (string Key, ModifierKeys Modifiers)? GetAccessibilityDefaultKey(KeyboardShortcutAction action) => action switch
    {
        KeyboardShortcutAction.NextMessage => (RightBracketKey, ModifierKeys.Control),
        KeyboardShortcutAction.PreviousMessage => (LeftBracketKey, ModifierKeys.Control),
        _ => null
    };
}
