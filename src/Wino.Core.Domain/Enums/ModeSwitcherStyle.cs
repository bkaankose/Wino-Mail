namespace Wino.Core.Domain.Enums;

/// <summary>
/// How the app mode switcher marks the selected mode. Stored in preferences: append new values, never reorder.
/// </summary>
public enum ModeSwitcherStyle
{
    /// <summary>An accent line under the selected icon; no highlight box.</summary>
    Underline,

    /// <summary>A neutral raised highlight with the accent line.</summary>
    Raised,

    /// <summary>An accent-tinted highlight with the icon in the text color.</summary>
    Tinted,

    /// <summary>An accent-tinted highlight with an accent icon.</summary>
    Accent,
}
