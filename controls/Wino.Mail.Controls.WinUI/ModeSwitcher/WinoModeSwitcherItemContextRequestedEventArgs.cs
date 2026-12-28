using Microsoft.UI.Xaml;
using Windows.Foundation;

namespace Wino.Mail.Controls.ModeSwitcher;

/// <summary>
/// Raised when the user asks for an item's context menu. <see cref="Position"/> is relative to <see cref="Anchor"/>,
/// and is null for a keyboard request. Set <see cref="Handled"/> when a menu was shown.
/// </summary>
public sealed class WinoModeSwitcherItemContextRequestedEventArgs(WinoModeSwitcherItem item, FrameworkElement anchor, Point? position) : EventArgs
{
    public WinoModeSwitcherItem Item { get; } = item;

    public FrameworkElement Anchor { get; } = anchor;

    public Point? Position { get; } = position;

    public bool Handled { get; set; }
}
