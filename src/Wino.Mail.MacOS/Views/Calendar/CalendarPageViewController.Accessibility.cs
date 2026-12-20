using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>
/// The Calendar parts of Accessibility mode: the period surface is the main list and the event details zone the open
/// item. The surface is one view that stays first responder after an event is deleted, so it needs no focus keeper.
/// </summary>
public sealed partial class CalendarPageViewController : IAccessibilityPaneHost
{
    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    [
        new AccessibilityPane(AccessibilityPaneKind.List, _surface, () => AccessibilityPanes.FocusView(_surface)),
        new AccessibilityPane(AccessibilityPaneKind.OpenItem, _detailsZone, () => AccessibilityPanes.FocusFirst(_detailsContent))
    ];
}
