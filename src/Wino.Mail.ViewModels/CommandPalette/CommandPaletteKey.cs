namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>The keys a head forwards from the palette's text box to <see cref="CommandPaletteViewModel.HandleKey"/>.</summary>
public enum CommandPaletteKey
{
    Up,
    Down,
    PageUp,
    PageDown,
    Enter,
    Escape,
    Tab,

    /// <summary>Ctrl+P, or ⌘P on the Mac.</summary>
    TogglePin,

    /// <summary>Alt+Up, or ⌥↑ on the Mac.</summary>
    MovePinUp,

    /// <summary>Alt+Down, or ⌥↓ on the Mac.</summary>
    MovePinDown
}
