namespace Wino.Mail.Controls.ModeSwitcher;

/// <summary>What a click on the selected item of a <see cref="WinoModeSwitcher"/> does.</summary>
public enum WinoModeSwitcherSelectionMode
{
    /// <summary>One item is always selected; a click on it changes nothing.</summary>
    Single,

    /// <summary>A click on the selected item clears the selection, and nothing may be selected.</summary>
    Toggle,
}
