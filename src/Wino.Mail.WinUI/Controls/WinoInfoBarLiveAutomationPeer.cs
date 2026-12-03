using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls;

internal sealed partial class WinoInfoBarLiveAutomationPeer(WinoInfoBar owner) : FrameworkElementAutomationPeer(owner)
{
    protected override string GetClassNameCore() => nameof(InfoBar);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.StatusBar;

    protected override AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Polite;

    protected override string GetNameCore()
        => AutomationProperties.GetName(owner) is { Length: > 0 } name ? name : owner.GetAnnouncementText();
}
