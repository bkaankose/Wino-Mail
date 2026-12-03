using System.Linq;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// Replaces WinUI's InfoBarAutomationPeer. InfoBar raises its opened and closed notifications only
/// through that peer, so with this one both are silent: the bar says nothing when it closes (WinUI
/// says "InfoBar dismissed", also for bars that close by themselves or are closed when a page
/// loads), and its message is spoken once from a live region when it opens.
/// </summary>
internal sealed partial class InfoBarLiveAutomationPeer : FrameworkElementAutomationPeer
{
    private readonly InfoBar _owner;

    public InfoBarLiveAutomationPeer(InfoBar owner)
        : base(owner)
    {
        _owner = owner;
    }

    public static void AnnounceOpened(InfoBar infoBar)
        => infoBar.DispatcherQueue.TryEnqueue(() =>
        {
            if (infoBar.IsOpen)
                CreatePeerForElement(infoBar)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });

    protected override string GetClassNameCore() => nameof(InfoBar);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.StatusBar;

    protected override AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Polite;

    protected override string GetNameCore()
    {
        if (!_owner.IsOpen)
            return AutomationProperties.GetName(_owner) ?? string.Empty;

        return string.Join(" ", new[] { _owner.Title, _owner.Message }.Where(static text => !string.IsNullOrWhiteSpace(text)));
    }
}
