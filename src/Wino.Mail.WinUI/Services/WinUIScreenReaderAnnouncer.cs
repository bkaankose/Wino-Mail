using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI.Interfaces;
using WinRT;

namespace Wino.Mail.WinUI.Services;

/// <summary>
/// Hands a short result to the screen reader as a UI Automation notification from the focused element of the active
/// window. Wino never speaks on its own; a screen reader that is not running ignores the notification.
/// </summary>
internal sealed class WinUIScreenReaderAnnouncer(IWinoWindowManager windowManager) : IScreenReaderAnnouncer
{
    private const string ActivityId = "WinoAccessibilityResult";

    public void Announce(string message)
    {
        // A result that arrives while no window is marked active, for example right after a dialog, goes to the main window.
        if (string.IsNullOrWhiteSpace(message) || (windowManager.ActiveWindow ?? WinoApplication.MainWindow) is not { } window)
            return;

        if (!window.DispatcherQueue.HasThreadAccess)
        {
            window.DispatcherQueue.TryEnqueue(() => Announce(message));
            return;
        }

        if (window.Content is not UIElement content)
            return;

        try
        {
            GetNotificationPeer(content)?.RaiseNotificationEvent(
                AutomationNotificationKind.ActionCompleted,
                AutomationNotificationProcessing.ImportantMostRecent,
                message,
                ActivityId);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "An accessibility announcement could not be raised.");
        }
    }

    // The window's root is a panel, and panels have no automation peer, so a notification raised there never reaches
    // the screen reader. The focused element has one; otherwise the first element under the root that has one is used.
    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static AutomationPeer? GetNotificationPeer(UIElement content)
    {
        if (content.XamlRoot is { } xamlRoot &&
            FocusManager.GetFocusedElement(xamlRoot) is UIElement focused &&
            GetPeer(focused) is { } focusedPeer)
        {
            return focusedPeer;
        }

        return FindPeer(content, depth: 0);
    }

    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    private static AutomationPeer? FindPeer(DependencyObject element, int depth)
    {
        if (element is UIElement uiElement && GetPeer(uiElement) is { } peer)
            return peer;

        if (depth >= 6)
            return null;

        var count = VisualTreeHelper.GetChildrenCount(element);
        for (var index = 0; index < count; index++)
        {
            if (FindPeer(VisualTreeHelper.GetChild(element, index), depth + 1) is { } childPeer)
                return childPeer;
        }

        return null;
    }

    private static AutomationPeer? GetPeer(UIElement element)
        => FrameworkElementAutomationPeer.FromElement(element) ?? FrameworkElementAutomationPeer.CreatePeerForElement(element);
}
