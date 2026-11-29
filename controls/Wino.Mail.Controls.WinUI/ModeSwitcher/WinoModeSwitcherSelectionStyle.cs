namespace Wino.Mail.Controls.ModeSwitcher;

/// <summary>How <see cref="WinoModeSwitcher"/> marks the selected item.</summary>
public enum WinoModeSwitcherSelectionStyle
{
    /// <summary>Only the accent indicator moves between items; no thumb fill.</summary>
    IndicatorOnly,

    /// <summary>A neutral raised thumb with a short accent indicator; the glyph keeps the text color.</summary>
    NeutralWithIndicator,

    /// <summary>The accent-tinted thumb with the glyph in the text color.</summary>
    AccentTintNeutralGlyph,

    /// <summary>An accent-tinted thumb under an accent glyph.</summary>
    AccentTint,
}
