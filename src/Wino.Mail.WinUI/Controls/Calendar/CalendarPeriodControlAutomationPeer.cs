using Microsoft.UI.Xaml.Automation.Peers;

namespace Wino.Mail.WinUI.Controls.Calendar;

internal sealed partial class CalendarPeriodControlAutomationPeer(CalendarPeriodControl owner)
    : FrameworkElementAutomationPeer(owner)
{
    protected override string GetClassNameCore() => nameof(CalendarPeriodControl);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
}
