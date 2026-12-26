using System;
using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

internal enum AccessibilityPaneKind
{
    Navigation,
    List,
    OpenItem,
    Header,
    Body
}

/// <summary>
/// One stop of the Accessibility mode pane keys. <see cref="Container"/> decides which pane holds focus; the focus
/// callback decides where focus lands when the pane is entered.
/// </summary>
internal sealed class AccessibilityPane(AccessibilityPaneKind kind, DependencyObject container, Func<bool>? focus = null)
{
    public AccessibilityPaneKind Kind { get; } = kind;

    public DependencyObject Container { get; } = container;

    public bool Focus() => focus?.Invoke() ?? AccessibilityPanes.FocusFirst(Container);
}

/// <summary>
/// A page that keeps "Stay in place after delete" for a removal it cannot follow from a list's collection: it is told
/// before a shortcut runs and after the shortcut's command has finished.
/// </summary>
internal interface IAccessibilityRemovalHost
{
    void PrepareKeyboardRemoval(Wino.Core.Domain.Enums.WinoApplicationMode mode, Wino.Core.Domain.Enums.KeyboardShortcutAction action, object? focusedElement);

    void CompleteKeyboardRemoval();
}

/// <summary>A page whose regions are stops of Next pane and Previous pane, in that order.</summary>
internal interface IAccessibilityPaneHost
{
    IReadOnlyList<AccessibilityPane> GetAccessibilityPanes();
}

/// <summary>A root page whose list needs its first load to finish before it can take focus.</summary>
internal interface IAccessibilityListHost
{
    System.Threading.Tasks.Task FocusListWhenLoadedAsync(bool announceEmpty);
}

internal static class AccessibilityPanes
{
    [DynamicWindowsRuntimeCast(typeof(Control))]
    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public static bool FocusFirst(DependencyObject? container)
    {
        if (container is null || !IsShown(container))
            return false;

        if (container is Control { IsTabStop: true, IsEnabled: true } control && control.Focus(FocusState.Keyboard))
            return true;

        return FocusManager.FindFirstFocusableElement(container) is UIElement element && element.Focus(FocusState.Keyboard);
    }

    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public static bool FocusElement(DependencyObject? element)
        => element is UIElement uiElement && IsShown(element) && uiElement.Focus(FocusState.Keyboard);

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public static bool IsShown(DependencyObject element)
        => element is not FrameworkElement frameworkElement ||
           (frameworkElement.Visibility == Visibility.Visible && frameworkElement.ActualWidth > 0 && frameworkElement.ActualHeight > 0);

    /// <summary>The innermost pane that holds <paramref name="focused"/>, or -1.</summary>
    public static int IndexOf(IReadOnlyList<AccessibilityPane> panes, DependencyObject? focused)
    {
        for (var current = focused; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            for (var index = 0; index < panes.Count; index++)
            {
                if (ReferenceEquals(panes[index].Container, current))
                    return index;
            }
        }

        return -1;
    }

    /// <summary>Moves focus to the next shown pane in <paramref name="direction"/>, wrapping round; skips panes that take no focus.</summary>
    public static bool Cycle(IReadOnlyList<AccessibilityPane> panes, DependencyObject? focused, int direction)
    {
        if (panes.Count == 0)
            return false;

        var current = IndexOf(panes, focused);
        for (var step = 1; step <= panes.Count; step++)
        {
            int index;
            if (current < 0)
                index = direction > 0 ? step - 1 : panes.Count - step;
            else
                index = ((current + direction * step) % panes.Count + panes.Count) % panes.Count;

            if (index == current)
                continue;

            if (panes[index].Focus())
                return true;
        }

        return false;
    }

    public static bool FocusKind(IReadOnlyList<AccessibilityPane> panes, AccessibilityPaneKind kind)
    {
        foreach (var pane in panes)
        {
            if (pane.Kind == kind && pane.Focus())
                return true;
        }

        return false;
    }

    /// <summary>Runs <paramref name="action"/> once the element is loaded and laid out.</summary>
    public static void RunWhenLoaded(FrameworkElement element, Action action)
    {
        if (element.IsLoaded)
        {
            element.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => action());
            return;
        }

        void Loaded(object sender, RoutedEventArgs args)
        {
            element.Loaded -= Loaded;
            element.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => action());
        }

        element.Loaded += Loaded;
    }
}
