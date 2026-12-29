using AppKit;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.SearchBar;

/// <summary>The Smart Search purple, shared by the search bar, the answer card and the reason line of a mail row.</summary>
public static class WinoSmartSearchStyle
{
    public static NSColor Border { get; } = Purple("WinoSmartSearchBorder", 0x8250DF, 0xB28DFF, 0x5A2CB0, 0xD9C2FF);
    public static NSColor Text { get; } = Purple("WinoSmartSearchText", 0x7A46D8, 0xB28DFF, 0x5A2CB0, 0xD9C2FF);
    public static NSColor Thumb { get; } = Purple("WinoSmartSearchThumb", 0x7A46D8, 0x8556EC, 0x5A2CB0, 0x7A46D8);
    public static NSColor Runner { get; } = WinoStyle.Dynamic(WinoStyle.Hex(0xD9C2FF), WinoStyle.Hex(0xF0E6FF));

    public static bool ReducesMotion => NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion;
    public static bool IncreasesContrast => NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldIncreaseContrast;

    // Two dynamic colours with the same name are equal to AppKit, which then keeps the old colour of a label or a glyph.
    private static NSColor Purple(string name, uint light, uint dark, uint lightContrast, uint darkContrast)
        => NSColor.GetColor(name, appearance =>
        {
            bool isDark = appearance.FindBestMatch([NSAppearance.NameAqua, NSAppearance.NameDarkAqua]) == NSAppearance.NameDarkAqua;
            return WinoStyle.Hex(IncreasesContrast ? isDark ? darkContrast : lightContrast : isDark ? dark : light);
        });
}
