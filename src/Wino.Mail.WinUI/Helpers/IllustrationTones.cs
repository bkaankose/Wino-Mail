using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Wino.Mail.Controls.Core.Illustrations;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

// Light and Dark each keep their own brush instance, mutated in place so ThemeResource references
// stay live. The colours come from WinoIllustrationPalette, which the other heads share.
public static class IllustrationTones
{
    private const string PaletteSuffix = "/Themes/WinoIllustrations.xaml";

    public static void Apply(Color lightThemeAccent, Color darkThemeAccent)
    {
        var palette = Application.Current.Resources.MergedDictionaries
            .FirstOrDefault(dictionary => dictionary.Source?.AbsoluteUri.EndsWith(PaletteSuffix, StringComparison.OrdinalIgnoreCase) == true);

        if (palette == null) return;

        ApplyTheme(palette, "Light", ToIllustrationColor(lightThemeAccent), isDark: false);
        ApplyTheme(palette, "Dark", ToIllustrationColor(darkThemeAccent), isDark: true);
    }

    [DynamicWindowsRuntimeCast(typeof(ResourceDictionary))]
    private static void ApplyTheme(ResourceDictionary palette, string themeKey, WinoIllustrationColor accent, bool isDark)
    {
        if (!palette.ThemeDictionaries.TryGetValue(themeKey, out var value) || value is not ResourceDictionary themeDictionary)
            return;

        SetBrush(themeDictionary, "WinoIllustrationDuoLowBrush", WinoIllustrationPalette.Low(accent, isDark));
        SetBrush(themeDictionary, "WinoIllustrationDuoHighBrush", WinoIllustrationPalette.High(accent, isDark));
    }

    [DynamicWindowsRuntimeCast(typeof(SolidColorBrush))]
    private static void SetBrush(ResourceDictionary themeDictionary, string key, WinoIllustrationColor color)
    {
        if (themeDictionary.TryGetValue(key, out var resource) && resource is SolidColorBrush brush)
            brush.Color = Color.FromArgb(255, color.R, color.G, color.B);
    }

    private static WinoIllustrationColor ToIllustrationColor(Color color) => new(color.R, color.G, color.B);
}
