using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// An InfoBar that screen readers hear once when it opens and not when it closes.
/// See <see cref="InfoBarLiveAutomationPeer"/>.
/// </summary>
public partial class QuietInfoBar : InfoBar
{
    public QuietInfoBar()
    {
        DefaultStyleKey = typeof(InfoBar);
        RegisterPropertyChangedCallback(IsOpenProperty, IsOpenChanged);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new InfoBarLiveAutomationPeer(this);

    private void IsOpenChanged(DependencyObject sender, DependencyProperty dp)
    {
        if (IsOpen)
            InfoBarLiveAutomationPeer.AnnounceOpened(this);
    }
}
