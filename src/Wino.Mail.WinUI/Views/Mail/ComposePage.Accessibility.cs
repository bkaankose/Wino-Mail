using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Wino.Mail.WinUI.Helpers;
using WinRT;

namespace Wino.Mail.WinUI.Views.Mail;

public sealed partial class ComposePage : IAccessibilityPaneHost
{
    private WeakReference<DependencyObject>? _lastAccessibilityFocus;

    /// <summary>In a pop-out window the pane keys alternate between the header and the editor.</summary>
    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    (AccessibilityPane[])[
        new(AccessibilityPaneKind.Header, ComposeHeaderPane, () => AccessibilityPanes.FocusElement(ToBox) || AccessibilityPanes.FocusFirst(ComposeHeaderPane)),
        new(AccessibilityPaneKind.Body, ComposeEditorPane, FocusEditorForAccessibility)
    ];

    /// <summary>The inline composer as a pane stop: back to where focus was in it, else the message body.</summary>
    internal bool FocusForAccessibility()
    {
        if (_lastAccessibilityFocus?.TryGetTarget(out var element) == true &&
            KeyboardFocusRecovery.IsWithin(element, this) &&
            AccessibilityPanes.FocusElement(element))
        {
            return true;
        }

        return FocusEditorForAccessibility();
    }

    private bool FocusEditorForAccessibility()
    {
        _ = EditorSession.FocusEditorAsync(true);
        return true;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void RememberAccessibilityFocus(object? originalSource)
    {
        if (originalSource is DependencyObject element)
            _lastAccessibilityFocus = new WeakReference<DependencyObject>(element);
    }
}
