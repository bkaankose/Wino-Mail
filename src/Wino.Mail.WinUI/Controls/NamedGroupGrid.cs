using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// A Grid that screen readers see as a group named by AutomationProperties.Name. They announce the
/// name once when focus enters the group, which reads text that has no Tab stop of its own.
/// </summary>
public partial class NamedGroupGrid : Grid
{
    protected override AutomationPeer OnCreateAutomationPeer() => new NamedGroupGridAutomationPeer(this);

    private sealed partial class NamedGroupGridAutomationPeer(NamedGroupGrid owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetClassNameCore() => nameof(NamedGroupGrid);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
    }
}
