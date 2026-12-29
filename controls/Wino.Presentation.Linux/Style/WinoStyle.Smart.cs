using System.Globalization;

namespace Wino.Presentation.Linux.Style;

/// <summary>
/// The Smart Search purple, one pair per scheme and the accent in high contrast. GTK 4.22 does not flip a
/// <c>prefers-color-scheme</c> block when the app changes the scheme, so the variables are reloaded instead.
/// </summary>
public static partial class WinoStyle
{
    private static readonly List<IDisposable> SmartWatches = [];
    private static Gtk.CssProvider? _smartProvider;

    public static bool IsHighContrast => Adw.StyleManager.GetDefault().GetHighContrast();

    /// <summary>The outline of the field and the text of a reason, as 0xRRGGBB.</summary>
    public static uint SmartColor => IsHighContrast ? Accent() : IsDark ? 0xB28DFFu : 0x8250DFu;

    /// <summary>The light that runs along the outline.</summary>
    public static uint SmartLightColor => IsHighContrast ? Accent() : IsDark ? 0xF0E6FFu : 0xD9C2FFu;

    /// <summary><see cref="SmartColor"/> as <c>#rrggbb</c>, for text markup.</summary>
    public static string SmartColorHex => Hex(SmartColor);

    private static bool IsDark => Adw.StyleManager.GetDefault().GetDark();

    private static void InstallSmart(Gdk.Display display)
    {
        _smartProvider = Gtk.CssProvider.New();
        _smartProvider.LoadFromString(SmartCss());
        Gtk.StyleContext.AddProviderForDisplay(display, _smartProvider, ApplicationPriority);
        var styles = Adw.StyleManager.GetDefault();
        SmartWatches.Add(GtkSignals.OnNotify(styles, "dark", ReloadSmart));
        SmartWatches.Add(GtkSignals.OnNotify(styles, "high-contrast", ReloadSmart));
    }

    private static void ReloadSmart() => _smartProvider?.LoadFromString(SmartCss());

    private static string SmartCss() => IsHighContrast
        ? ":root { --wino-smart: var(--accent-color); --wino-smart-thumb: var(--accent-bg-color); --wino-smart-thumb-fg: var(--accent-fg-color); --wino-smart-tint: transparent; --wino-smart-glow: transparent; --wino-smart-glow-strong: transparent; }"
        : IsDark
            ? ":root { --wino-smart: #b28dff; --wino-smart-thumb: #8556ec; --wino-smart-thumb-fg: #ffffff; --wino-smart-tint: rgba(178, 141, 255, 0.14); --wino-smart-glow: rgba(178, 141, 255, 0.45); --wino-smart-glow-strong: rgba(178, 141, 255, 0.75); }"
            : ":root { --wino-smart: #8250df; --wino-smart-thumb: #7a46d8; --wino-smart-thumb-fg: #ffffff; --wino-smart-tint: rgba(130, 80, 223, 0.10); --wino-smart-glow: rgba(130, 80, 223, 0.45); --wino-smart-glow-strong: rgba(130, 80, 223, 0.75); }";

    private static uint Accent()
    {
        var accent = Adw.StyleManager.GetDefault().GetAccentColorRgba();
        return ((uint)Math.Round(accent.Red * 255) << 16) | ((uint)Math.Round(accent.Green * 255) << 8) | (uint)Math.Round(accent.Blue * 255);
    }

    private static string Hex(uint color) => "#" + color.ToString("x6", CultureInfo.InvariantCulture);
}
