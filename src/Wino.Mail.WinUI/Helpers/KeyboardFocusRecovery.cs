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

        if (focused is null || IsParkedFrame(focused))
            return true;

        // An element outside the content is either in an open popup (a menu, a dialog), placed there on purpose, or
        // it has just left the tree and WinUI has not moved focus yet.
        if (!IsWithin(focused, content))
            return !IsInOpenPopup(focused, root);

        var page = FindHostPage(focused);

        return page is null || page.IsNavigationChrome || !IsCurrentPage(page);
    }

    private static bool IsCurrentPage(BasePage page) => page.Frame is not { } frame || ReferenceEquals(frame.Content, page);

    private static bool IsInOpenPopup(DependencyObject element, XamlRoot root)
    {
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root))
        {
            if (popup.Child is { } child && IsWithin(element, child))
                return true;
        }

        return false;
    }

    public static void TryFocus(DependencyObject target)
        => _ = FocusManager.TryFocusAsync(target, FocusState.Programmatic);

    /// <summary>Moves focus at once, unlike <see cref="TryFocus"/>, so no other element is focused in between.</summary>
    [DynamicWindowsRuntimeCast(typeof(UIElement))]
    [DynamicWindowsRuntimeCast(typeof(Microsoft.UI.Xaml.Documents.Hyperlink))]
    public static bool TryFocusNow(DependencyObject target) => target switch
    {
        UIElement uiElement => uiElement.Focus(FocusState.Programmatic),
        Microsoft.UI.Xaml.Documents.Hyperlink hyperlink => hyperlink.Focus(FocusState.Programmatic),
        _ => false
    };

    /// <summary>
    /// Where focus goes when the control the user worked in went away and nothing better is known: the selected (or
    /// first) item of the first list on screen, such as the message the composer was opened over, or else the first
    /// focusable element.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(ListViewBase))]
    public static DependencyObject? FindPreferredFocusTarget(DependencyObject root)
    {
        foreach (var list in root.FindDescendants<ListViewBase>())
        {
            if (list.Visibility != Visibility.Visible || list.ActualHeight <= 0 || list.Items.Count == 0)
                continue;

            var index = list.SelectedIndex >= 0 ? list.SelectedIndex : 0;

            if (list.ContainerFromIndex(index) is { } container)
                return container;
        }

        return FocusManager.FindFirstFocusableElement(root);
    }

    #region Parking

    // While a frame replaces the page that holds focus, focus waits on the frame itself. A frame has no automation
    // peer, so screen readers say nothing there, whereas WinUI's own fallback is the title bar's first button, which
    // screen readers read before the new page takes focus.
    private static WeakReference<Frame>? s_parkedFrame;

    private static bool IsParkedFrame(DependencyObject element)
        => s_parkedFrame is { } parked && parked.TryGetTarget(out var frame) && ReferenceEquals(frame, element);

    /// <summary>Moves focus out of the page a frame is about to remove and onto the frame, which stays.</summary>
    public static void Park(Frame frame, Page leavingPage)
    {
        var focused = GetFocusedElement(frame.XamlRoot);

        if (focused is null || !IsWithin(focused, leavingPage))
            return;

        Unpark();

        frame.IsTabStop = true;
        if (!frame.Focus(FocusState.Programmatic))
        {
            frame.IsTabStop = false;
            return;
        }

        s_parkedFrame = new WeakReference<Frame>(frame);

        // A cancelled navigation keeps the page; focus then goes back where it was. A page of this app takes focus
        // from the frame itself once it has loaded; any other content gives it to the frame's surroundings.
        frame.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ReleaseParkedFocus(frame, leavingPage, focused));
    }

    [DynamicWindowsRuntimeCast(typeof(BasePage))]
    private static void ReleaseParkedFocus(Frame frame, Page leavingPage, DependencyObject focused)
    {
        if (!IsParkedFrame(frame))
            return;

        if (ReferenceEquals(frame.Content, leavingPage))
        {
            TryFocusNow(focused);
        }
        else if (frame.Content is BasePage)
        {
            return;
        }
        else if (FindHostPage(VisualTreeHelper.GetParent(frame)) is { IsNavigationChrome: false } host
            && FindPreferredFocusTarget(host) is { } target)
        {
            TryFocusNow(target);
        }

        Unpark();
    }

    public static void Unpark()
    {
        if (s_parkedFrame is { } parked && parked.TryGetTarget(out var frame))
            frame.IsTabStop = false;

        s_parkedFrame = null;
    }

    #endregion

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
