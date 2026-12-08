using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Widget;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// How a virtual folder's colors draw outside the pane (Windows XamlHelpers.GetVirtualFolderChip*Brush): the name on its
/// background chip, in its text color or, without one, in black or white for contrast; a text color alone colors the
/// plain name and the icon. Without colors the name keeps the theme's text color.
/// </summary>
internal static class VirtualFolderViews
{
    public static void ApplyChip(Context context, TextView name, WinoIconView? glyph, string? textColorHex, string? backgroundColorHex, Color? defaultText = null)
    {
        var fill = WinoColors.FromHexString(backgroundColorHex);
        var text = WinoColors.FromHexString(textColorHex);
        var nameColor = text ?? (fill is { } background ? WinoColors.ReadableText(background) : defaultText ?? WinoColors.PrimaryText(context));
        name.SetTextColor(nameColor);
        if (fill is { } color)
        {
            var chip = new GradientDrawable();
            chip.SetColor(color);
            chip.SetCornerRadius(WinoUnits.DpF(context, 3));
            name.Background = chip;
            int padding = WinoUnits.Dp(context, 4);
            name.SetPaddingRelative(padding, 0, padding, 0);
        }
        else
        {
            name.Background = null;
            name.SetPaddingRelative(0, 0, 0, 0);
        }
        if (glyph is not null)
        {
            glyph.Colorful = false;
            glyph.SetTextColor(text ?? defaultText ?? WinoColors.PrimaryText(context));
        }
    }

    /// <summary>The WCAG contrast ratio of two colors (the icon and colors dialog warns under 4.5:1).</summary>
    public static double ContrastRatio(Color first, Color second)
    {
        static double Channel(int value)
        {
            var channel = value / 255d;
            return channel <= 0.03928 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }
        static double Luminance(Color color) => 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }
}
