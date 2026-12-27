using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Wino.Mail.WinUI.Rendering;
using WinRT;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// Resolves the ReplyBubble brushes for the light and the dark theme at once, whatever theme the app has: the message
/// can have the other one.
/// </summary>
public sealed partial class ReplyBubblePalette : UserControl
{
    public ReplyBubblePalette()
    {
        InitializeComponent();
    }

    internal ReplyBubbleColors GetLightColors() => Read(LightColors);

    internal ReplyBubbleColors GetDarkColors() => Read(DarkColors);

    private static ReplyBubbleColors Read(Grid grid) => new(
        At(grid, 0), At(grid, 1), At(grid, 2), At(grid, 3), At(grid, 4), At(grid, 5),
        At(grid, 6), At(grid, 7), At(grid, 8), At(grid, 9), At(grid, 10));

    [DynamicWindowsRuntimeCast(typeof(Border))]
    [DynamicWindowsRuntimeCast(typeof(SolidColorBrush))]
    private static Color At(Grid grid, int index)
        => grid.Children[index] is Border { Background: SolidColorBrush brush } ? brush.Color with { A = (byte)(brush.Color.A * brush.Opacity) } : default;
}
