namespace Wino.Mail.Controls.Core.Illustrations;

public readonly record struct WinoIllustrationColor(byte R, byte G, byte B);

/// <summary>
/// Colours of the empty-state illustrations. Low and High are Material 3 style tonal neutrals: a
/// little of the accent hue mixed into a neutral base in Oklab, so the greys follow the user's
/// accent. Pass the accent the app renders in that theme (the lighter variant in dark).
/// </summary>
public static class WinoIllustrationPalette
{
    private static readonly WinoIllustrationColor LightLowBase = new(0xEC, 0xEE, 0xF1);
    private static readonly WinoIllustrationColor LightHighBase = new(0xDA, 0xDD, 0xE2);
    private static readonly WinoIllustrationColor DarkLowBase = new(0x2C, 0x2D, 0x30);
    private static readonly WinoIllustrationColor DarkHighBase = new(0x3C, 0x3E, 0x42);

    public static WinoIllustrationColor Low(WinoIllustrationColor accent, bool isDark)
        => isDark ? MixOklab(accent, DarkLowBase, 0.12) : MixOklab(accent, LightLowBase, 0.10);

    public static WinoIllustrationColor High(WinoIllustrationColor accent, bool isDark)
        => isDark ? MixOklab(accent, DarkHighBase, 0.20) : MixOklab(accent, LightHighBase, 0.22);

    public static WinoIllustrationColor Warm(bool isDark)
        => isDark ? new(0xF5, 0xC0, 0x5C) : new(0xF2, 0xB3, 0x3D);

    public static WinoIllustrationColor MixOklab(WinoIllustrationColor color, WinoIllustrationColor baseColor, double amount)
    {
        var (l1, a1, b1) = ToOklab(color);
        var (l2, a2, b2) = ToOklab(baseColor);

        return FromOklab(
            l2 + ((l1 - l2) * amount),
            a2 + ((a1 - a2) * amount),
            b2 + ((b1 - b2) * amount));
    }

    private static (double L, double A, double B) ToOklab(WinoIllustrationColor color)
    {
        var r = ToLinear(color.R);
        var g = ToLinear(color.G);
        var b = ToLinear(color.B);

        var l = Math.Cbrt((0.4122214708 * r) + (0.5363325363 * g) + (0.0514459929 * b));
        var m = Math.Cbrt((0.2119034982 * r) + (0.6806995451 * g) + (0.1073969566 * b));
        var s = Math.Cbrt((0.0883024619 * r) + (0.2817188376 * g) + (0.6299787005 * b));

        return (
            (0.2104542553 * l) + (0.7936177850 * m) - (0.0040720468 * s),
            (1.9779984951 * l) - (2.4285922050 * m) + (0.4505937099 * s),
            (0.0259040371 * l) + (0.7827717662 * m) - (0.8086757660 * s));
    }

    private static WinoIllustrationColor FromOklab(double lightness, double a, double b)
    {
        var l = Math.Pow(lightness + (0.3963377774 * a) + (0.2158037573 * b), 3);
        var m = Math.Pow(lightness - (0.1055613458 * a) - (0.0638541728 * b), 3);
        var s = Math.Pow(lightness - (0.0894841775 * a) - (1.2914855480 * b), 3);

        return new(
            ToByte((4.0767416621 * l) - (3.3077115913 * m) + (0.2309699292 * s)),
            ToByte((-1.2684380046 * l) + (2.6097574011 * m) - (0.3413193965 * s)),
            ToByte((-0.0041960863 * l) - (0.7034186147 * m) + (1.7076147010 * s)));
    }

    private static double ToLinear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte ToByte(double linear)
    {
        var c = linear <= 0.0031308 ? linear * 12.92 : (1.055 * Math.Pow(linear, 1 / 2.4)) - 0.055;
        return (byte)Math.Round(Math.Clamp(c, 0, 1) * 255);
    }
}
