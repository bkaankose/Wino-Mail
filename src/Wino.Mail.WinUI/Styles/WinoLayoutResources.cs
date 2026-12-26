using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT;

namespace Wino.Mail.WinUI.Styles;

/// <summary>
/// Margins, corners and separator lines of the shell, mail list, reading pane and composer, each with its normal and
/// its flat layout value. The values live in the theme dictionaries because a theme switch re-reads only those.
/// </summary>
public sealed partial class WinoLayoutResources : ResourceDictionary
{
    private const string LightThemeKey = "Light";
    private const string DarkThemeKey = "Dark";
    private const string HighContrastThemeKey = "HighContrast";
    private const string IdentityKey = "MailListCardMargin";

    private static readonly string[] ThemeKeys = [LightThemeKey, DarkThemeKey, HighContrastThemeKey];

    // Stands for a brush, which is created per theme because the line color differs.
    private enum LayoutBrush { Transparent, Line }

    // A row without a normal value belongs to WinUI, an app theme or an alias in DataTemplates.xaml.
    // The normal layout removes the key so that the original applies again.
    private static readonly (string Key, object? Normal, object Flat)[] Rows =
    [
        // Navigation frame and title bar
        ("NavigationViewContentGridCornerRadius", null, new CornerRadius(0)),
        ("OverlayCornerRadius", null, new CornerRadius(0)),
        ("NavigationViewContentGridBorderThickness", null, new Thickness(1, 0, 0, 0)),
        ("NavigationViewBorderThickness", null, new Thickness(0)),
        ("NavigationViewContentGridBorderBrush", null, LayoutBrush.Line),
        ("NavigationViewItemSeparatorForeground", null, LayoutBrush.Line),
        ("WinoNavigationViewItemCornerRadius", null, new CornerRadius(0)),
        ("ShellContentTopSeparatorHeight", 0d, 1d),
        ("ShellContentTopSeparatorBrush", LayoutBrush.Transparent, LayoutBrush.Line),

        // Mail list
        (IdentityKey, new Thickness(6, 2, 6, 2), new Thickness(0)),
        ("MailListCardPadding", new Thickness(5, 5, 5, 0), new Thickness(0)),
        ("MailListCardCornerRadius", new CornerRadius(8), new CornerRadius(0)),
        ("MailListCardBorderThickness", new Thickness(1), new Thickness(0, 0, 1, 0)),
        ("MailListCardBorderBrush", null, LayoutBrush.Line),
        ("MailListRootPadding", new Thickness(0, 2, 0, 0), new Thickness(0)),
        ("MailRenderingGridMargin", new Thickness(0, 3, 8, 4), new Thickness(0)),
        ("MailListGroupPadding", new Thickness(4, 0, 4, 4), new Thickness(0)),
        ("MailListHeaderCornerRadius", new CornerRadius(6), new CornerRadius(0)),
        ("MailListHeaderMargin", new Thickness(0, 0, 0, 6), new Thickness(0)),
        ("WinoMailItemContainerCornerRadius", new CornerRadius(4), new CornerRadius(0)),
        ("WinoMailItemContainerMargin", new Thickness(0, 2, 0, 2), new Thickness(0)),
        ("WinoMailItemContainerBorderThickness", new Thickness(0), new Thickness(0, 0, 0, 1)),
        ("WinoMailItemContainerBorderBrush", LayoutBrush.Transparent, LayoutBrush.Line),

        // Reading pane and composer
        ("ReadingPaneCardBorderThickness", new Thickness(1), new Thickness(0)),
        ("ReadingPaneCardCornerRadius", new CornerRadius(8), new CornerRadius(0)),
        ("ReadingPaneFrameMargin", new Thickness(0, 2, 0, 0), new Thickness(0)),
        ("ReadingPaneRowSpacing", 7d, 0d),
        ("ReadingPaneBodyMargin", new Thickness(0, 6, 0, 0), new Thickness(0)),
        ("ReadingPaneBodyCornerRadius", new CornerRadius(8), new CornerRadius(0)),
        ("ReadingPaneBodyBorderThickness", new Thickness(1), new Thickness(0)),
        ("ReadingPaneHeaderBackgroundOpacity", 1d, 1d),
        ("ReadingPaneHeaderBlurBrush", LayoutBrush.Transparent, LayoutBrush.Transparent),

        // Pop-out windows
        ("PopoutContentPadding", new Thickness(4, 32, 4, 4), new Thickness(0, 32, 0, 0)),
        ("PopoutTitleBarBackground", LayoutBrush.Transparent, LayoutBrush.Transparent),
    ];

    public WinoLayoutResources()
    {
        foreach (var themeKey in ThemeKeys)
            ThemeDictionaries[themeKey] = new ResourceDictionary();

        Write(this, isFlat: false);
    }

    /// <summary>
    /// Writes the normal or the flat values into the dictionary that App.xaml merges.
    /// The caller refreshes the theme so that loaded elements read them.
    /// </summary>
    public static void Apply(ResourceDictionary applicationResources, bool isFlat)
        => Write(applicationResources.MergedDictionaries.First(IsLayoutDictionary), isFlat);

    [DynamicWindowsRuntimeCast(typeof(ResourceDictionary))]
    private static bool IsLayoutDictionary(ResourceDictionary dictionary)
        => dictionary.ThemeDictionaries.TryGetValue(LightThemeKey, out var light)
            && light is ResourceDictionary lightDictionary
            && lightDictionary.ContainsKey(IdentityKey);

    [DynamicWindowsRuntimeCast(typeof(ResourceDictionary))]
    private static void Write(ResourceDictionary layoutDictionary, bool isFlat)
    {
        foreach (var themeKey in ThemeKeys)
        {
            var themeDictionary = (ResourceDictionary)layoutDictionary.ThemeDictionaries[themeKey];

            foreach (var (key, normal, flat) in Rows)
            {
                var value = isFlat ? flat : normal;

                if (value == null)
                    themeDictionary.Remove(key);
                else
                    themeDictionary[key] = value is LayoutBrush brush ? CreateBrush(brush, themeKey) : value;
            }
        }
    }

    private static SolidColorBrush CreateBrush(LayoutBrush brush, string themeKey)
        => new(brush == LayoutBrush.Transparent ? Colors.Transparent : GetLineColor(themeKey));

    private static Color GetLineColor(string themeKey) => themeKey switch
    {
        LightThemeKey => Color.FromArgb(0x33, 0, 0, 0),
        DarkThemeKey => Color.FromArgb(0xFF, 0, 0, 0),
        _ => new UISettings().UIElementColor(UIElementType.WindowText)
    };
}