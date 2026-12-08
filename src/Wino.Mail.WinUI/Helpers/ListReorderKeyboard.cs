using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>Alt+Up and Alt+Down move the focused row of a reorderable list; the move is announced to screen readers.</summary>
internal static class ListReorderKeyboard
{
    /// <summary>The offset of an Alt+Up or Alt+Down press, or 0 for any other key.</summary>
    public static int GetMoveOffset(KeyRoutedEventArgs args)
    {
        var isAltDown = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu)
                         & Windows.UI.Core.CoreVirtualKeyStates.Down) == Windows.UI.Core.CoreVirtualKeyStates.Down;

        if (!isAltDown)
            return 0;

        return args.Key switch
        {
            VirtualKey.Up => -1,
            VirtualKey.Down => 1,
            _ => 0
        };
    }

    /// <summary>The item of the row that holds keyboard focus, or null.</summary>
    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    [DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    public static object? GetFocusedItem(ListViewBase list)
    {
        if (list.XamlRoot == null)
            return null;

        var current = FocusManager.GetFocusedElement(list.XamlRoot) as DependencyObject;

        while (current != null && !ReferenceEquals(current, list))
        {
            if (current is ListViewItem container)
                return list.ItemFromContainer(container);

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    /// <summary>Puts focus back on the moved row, whose container was recreated by the move.</summary>
    [DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    public static void FocusItem(ListViewBase list, object item)
    {
        list.UpdateLayout();

        if (list.ContainerFromItem(item) is ListViewItem container)
            container.Focus(FocusState.Keyboard);
    }

    public static void Announce(UIElement element, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var peer = FrameworkElementAutomationPeer.FromElement(element) ?? FrameworkElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseNotificationEvent(
            Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationKind.ActionCompleted,
            Microsoft.UI.Xaml.Automation.Peers.AutomationNotificationProcessing.ImportantMostRecent,
            text,
            "ListRowMoved");
    }
}
