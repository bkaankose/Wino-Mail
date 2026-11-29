namespace Wino.Mail.Controls.ModeSwitcher;

/// <summary>How a horizontal <see cref="WinoModeSwitcher"/> sizes itself.</summary>
public enum WinoModeSwitcherPresentation
{
    /// <summary>A floating card whose items share the available width.</summary>
    Card,

    /// <summary>A flat, content-sized group of fixed-width items, for toolbars and title bars.</summary>
    Inline,
}
