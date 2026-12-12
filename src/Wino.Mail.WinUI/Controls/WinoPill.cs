using Microsoft.UI.Xaml.Controls.Primitives;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// A small rounded toggle for one offered detail, such as a date the local model read in typed text. Its look comes
/// from a style: <c>DefaultWinoPillStyle</c> takes its brushes from the selected app theme, and other pill styles can
/// sit beside it later.
/// </summary>
public sealed partial class WinoPill : ToggleButton
{
    public WinoPill()
    {
        DefaultStyleKey = typeof(WinoPill);
    }
}
