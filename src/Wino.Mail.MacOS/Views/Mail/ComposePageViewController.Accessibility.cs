using AppKit;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>The composer's parts of Accessibility mode (Windows ComposePage.Accessibility).</summary>
public sealed partial class ComposePageViewController : IAccessibilityPaneHost
{
    /// <summary>In a pop-out window the pane keys alternate between the header fields and the message body.</summary>
    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    [
        new AccessibilityPane(AccessibilityPaneKind.Header, View, () => AccessibilityPanes.FocusView(_toField) || AccessibilityPanes.FocusFirst(View)),
        new AccessibilityPane(AccessibilityPaneKind.Body, _webView, FocusForAccessibility)
    ];

    /// <summary>The inline composer as a pane stop: the message body, or the header when the body cannot take focus.</summary>
    internal bool FocusForAccessibility()
        => AccessibilityPanes.FocusView(_webView) || AccessibilityPanes.FocusView(_toField) || AccessibilityPanes.FocusFirst(View);
}
