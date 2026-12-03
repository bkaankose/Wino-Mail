using System;
using System.Collections.Generic;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// When the focused control leaves the tree (its page was navigated away, or the dialog or menu that held it closed),
/// WinUI moves focus to the first focusable element of the window: the title bar's Toggle Navigation button. A screen
/// reader then reads the title bar instead of what the user just opened. These helpers tell that fallback apart from a
/// focus that someone placed on purpose and move focus back into the content.
/// </summary>
internal static class KeyboardFocusRecovery
{
    private static WeakReference<DependencyObject>? s_lastContentFocus;
    private static bool s_isTracking;

    /// <summary>Remembers the last focused element outside popups, so a dialog opened from a menu can return there.</summary>
    public static void EnsureTracking()
    {
        if (s_isTracking)
            return;

        s_isTracking = true;
        FocusManager.GotFocus += FocusManagerGotFocus;
    }

    private static void FocusManagerGotFocus(object? sender, FocusManagerGotFocusEventArgs e)
    {
        if (e.NewFocusedElement is { } element && GetXamlRoot(element)?.Content is { } content && IsWithin(element, content))
            s_lastContentFocus = new WeakReference<DependencyObject>(element);
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    public static DependencyObject? GetFocusedElement(XamlRoot? root)
        => root is null ? null : FocusManager.GetFocusedElement(root) as DependencyObject;

    public static bool IsWithin(DependencyObject? element, DependencyObject ancestor)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }

        return false;
    }

    [DynamicWindowsRuntimeCast(typeof(BasePage))]
    public static BasePage? FindHostPage(DependencyObject? element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is BasePage page)
                return page;
        }

        return null;
    }

    /// <summary>
    /// True when nothing has focus, or focus sits in the shell's chrome (title bar, navigation pane, mode switcher) or
    /// in a page that is being navigated away. Focus inside a current content page or inside a popup was put there on
    /// purpose and is left alone.
    /// </summary>
    public static bool HasFocusFallenBack(XamlRoot? root)
    {
        if (root?.Content is not { } content)
            return false;

        var focused = GetFocusedElement(root);

        if (focused is null)
            return true;

        if (!IsWithin(focused, content))
            return false;

        var page = FindHostPage(focused);

        return page is null || page.IsNavigationChrome || !IsCurrentPage(page);
    }

    private static bool IsCurrentPage(BasePage page) => page.Frame is not { } frame || ReferenceEquals(frame.Content, page);

    public static void TryFocus(DependencyObject target)
        => _ = FocusManager.TryFocusAsync(target, FocusState.Programmatic);

    /// <summary>Records where focus is before a dialog opens, so <see cref="FocusSnapshot.Restore"/> can return there.</summary>
    public static FocusSnapshot? Capture(XamlRoot? root)
    {
        if (root?.Content is not { } content)
            return null;

        var focused = GetFocusedElement(root);

        // A menu item that opened the dialog is gone once the menu closes; its menu returns focus to the last
        // element in the content.
        if (focused is null || !IsWithin(focused, content))
        {
            focused = s_lastContentFocus is { } last && last.TryGetTarget(out var element) && IsWithin(element, content)
                ? element
                : null;
        }

        if (focused is null)
            return null;

        var ancestors = new List<WeakReference<DependencyObject>>();
        for (var current = VisualTreeHelper.GetParent(focused); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            ancestors.Add(new WeakReference<DependencyObject>(current));
        }

        return new FocusSnapshot(root, new WeakReference<DependencyObject>(focused), ancestors);
    }

    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    [DynamicWindowsRuntimeCast(typeof(Microsoft.UI.Xaml.Documents.TextElement))]
    private static XamlRoot? GetXamlRoot(DependencyObject element) => element switch
    {
        UIElement uiElement => uiElement.XamlRoot,
        Microsoft.UI.Xaml.Documents.TextElement textElement => textElement.XamlRoot,
        _ => null
    };

    internal sealed class FocusSnapshot(XamlRoot root, WeakReference<DependencyObject> element, List<WeakReference<DependencyObject>> ancestors)
    {
        /// <summary>
        /// Returns focus to the recorded element after a dialog closed, or into its closest ancestor still on screen
        /// when the element went away. Does nothing when focus already landed somewhere deliberate.
        /// </summary>
        public void Restore()
        {
            root.Content?.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RestoreNow);
        }

        private void RestoreNow()
        {
            if (root.Content is not { } content || !HasFocusFallenBack(root))
                return;

            if (element.TryGetTarget(out var target) && IsWithin(target, content) && IsFocusable(target))
            {
                TryFocus(target);
                return;
            }

            foreach (var ancestor in ancestors)
            {
                if (!ancestor.TryGetTarget(out var candidate) || !IsWithin(candidate, content))
                    continue;

                if (FocusManager.FindFirstFocusableElement(candidate) is { } first)
                {
                    TryFocus(first);
                    return;
                }
            }
        }

        [DynamicWindowsRuntimeCast(typeof(Control))]
        [DynamicWindowsRuntimeCast(typeof(UIElement))]
        private static bool IsFocusable(DependencyObject candidate) => candidate switch
        {
            Control control => control.IsEnabled && control.Visibility == Visibility.Visible,
            UIElement uiElement => uiElement.Visibility == Visibility.Visible,
            _ => true
        };
    }
}
