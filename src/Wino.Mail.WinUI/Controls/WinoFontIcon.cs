using CommunityToolkit.WinUI;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// Icon from the WinoIcons fonts. FontFamily comes from the implicit style in Styles/WinoIcons.xaml,
/// which follows the element theme and the user's icon style, so it is never set here.
/// FontSize is left to FontIcon's default and to the hosting control (AppBarButton, NavigationViewItem...).
/// </summary>
public partial class WinoFontIcon : FontIcon
{
    [GeneratedDependencyProperty(DefaultValue = WinoIconGlyph.None)]
    public partial WinoIconGlyph Icon { get; set; }

    /// <summary>A hex color for the glyph. Empty leaves the foreground to the host, so it keeps its theme and states.</summary>
    [GeneratedDependencyProperty(DefaultValue = "")]
    public partial string ColorHex { get; set; }

    partial void OnIconChanged(WinoIconGlyph newValue) => Glyph = WinoIconGlyphs.GetGlyph(newValue);

    partial void OnColorHexChanged(string newValue)
    {
        if (string.IsNullOrWhiteSpace(newValue))
            ClearValue(ForegroundProperty);
        else
            Foreground = Helpers.XamlHelpers.GetSolidColorBrushFromHex(newValue);
    }
}
