using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace Wino.Mail.WinUI.Controls.Calendar;

public sealed partial class CalendarPeriodControl
{
    private string? _announcedPeriod;

    // The surface is a tab stop for its period keys; without a peer a screen reader announces nothing there.
    protected override AutomationPeer OnCreateAutomationPeer() => new CalendarPeriodControlAutomationPeer(this);

    private void RegisterAccessibleNameAnnouncement()
        => RegisterPropertyChangedCallback(AutomationProperties.NameProperty, AccessibleNameChanged);

    // The surface is named after the visible period, and the arrow keys change it while focus stays here. Screen
    // readers do not speak a name change of the focused element, so the new period is announced. The name is set
    // more than once for one move; the same period is announced once.
    private void AccessibleNameChanged(DependencyObject sender, DependencyProperty property)
    {
        if (FocusState == FocusState.Unfocused)
        {
            _announcedPeriod = null;
            return;
        }

        if (AutomationProperties.GetName(this) is not { Length: > 0 } name ||
            name == _announcedPeriod ||
            FrameworkElementAutomationPeer.FromElement(this) is not { } peer)
        {
            return;
        }

        var previous = _announcedPeriod ?? string.Empty;
        _announcedPeriod = name;
        peer.RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, previous, name);
    }
}
