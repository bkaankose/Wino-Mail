namespace Wino.Mail.Controls.ModeSwitcher;

/// <summary>How a horizontal <see cref="WinoModeSwitcher"/> sizes itself.</summary>
public enum WinoModeSwitcherPresentation
{
    /// <summary>A floating card whose items share the available width.</summary>
    Card,

    /// <summary>A flat, content-sized group of fixed-width items, for toolbars and title bars.</summary>
    Inline,

    /// <summary>Items share the available width like <see cref="Card"/>, but without the floating card: no margin,
    /// corners or shadow, only a thin line on top (flat layout).</summary>
    Flush,
}
