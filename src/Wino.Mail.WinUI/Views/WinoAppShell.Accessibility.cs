using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Views.Mail;
using WinRT;

namespace Wino.Mail.WinUI.Views;

/// <summary>
/// The window-level parts of Accessibility mode: the pane and mode keys, focusing the main list when a mode appears,
/// and the list after a folder chosen from the keyboard. Each returns at once when its option is not in effect.
/// </summary>
public sealed partial class WinoAppShell
{
    private readonly AccessibilityBehavior _accessibility = WinoApplication.Current.Services.GetRequiredService<AccessibilityBehavior>();
    private bool _isAccessibilityListFocusPending;
    private bool _wasNavigationInvokedByPointer;
    private bool _isAccessibilityOfferChecked;
    private long _holdFallbackFocusUntil;
    private object? _holdLeavingContent;

    // Long enough for a mode's first page and its list to load; the hold ends earlier once the list has focus.
    private const long FallbackFocusHoldMilliseconds = 3000;

    /// <summary>Handles the keys of Accessibility mode. Returns whether the key did something.</summary>
    internal bool HandleAccessibilityShortcut(KeyboardShortcutTriggerDetails details)
    {
        if (AccessibilityShortcuts.IsPaneAction(details.Action))
        {
            if (!_accessibility.PaneAndItemKeys)
                return false;

            var panes = GetShellPanes();
            var focused = KeyboardFocusRecovery.GetFocusedElement(XamlRoot);
            return details.Action switch
            {
                KeyboardShortcutAction.NextPane => AccessibilityPanes.Cycle(panes, focused, 1),
                KeyboardShortcutAction.PreviousPane => AccessibilityPanes.Cycle(panes, focused, -1),
                KeyboardShortcutAction.GoToNavigationPane => AccessibilityPanes.FocusKind(panes, AccessibilityPaneKind.Navigation),
                KeyboardShortcutAction.GoToList => AccessibilityPanes.FocusKind(panes, AccessibilityPaneKind.List),
                KeyboardShortcutAction.GoToOpenItem => AccessibilityPanes.FocusKind(panes, AccessibilityPaneKind.OpenItem),
                _ => false
            };
        }

        if (AccessibilityShortcuts.GetTargetMode(details.Action) is { } targetMode)
        {
            if (!_accessibility.PaneAndItemKeys)
                return false;

            if (ViewModel.CurrentMode == targetMode)
            {
                FocusMainListForAccessibility();
                return true;
            }

            // The old page leaves before the new mode is activated, so the hold starts here.
            BeginFallbackFocusHold(targetMode);

            return ViewModel.NavigationService.ChangeApplicationMode(targetMode);
        }

        if (AccessibilityShortcuts.IsMessageAction(details.Action))
        {
            return _accessibility.PaneAndItemKeys &&
                   ViewModel.CurrentMode == WinoApplicationMode.Mail &&
                   InnerShellFrame.Content is MailListPage mailListPage &&
                   mailListPage.OpenAdjacentMessageForAccessibility(details.Action == KeyboardShortcutAction.NextMessage ? 1 : -1);
        }

        return false;
    }

    private List<AccessibilityPane> GetShellPanes()
    {
        var panes = new List<AccessibilityPane>
        {
            new(AccessibilityPaneKind.Navigation, GetNavigationPaneContainer(), FocusNavigationPane)
        };

        if (InnerShellFrame.Content is IAccessibilityPaneHost host)
            panes.AddRange(host.GetAccessibilityPanes());

        return panes;
    }

    // The navigation view also hosts the page, so only its pane counts as the navigation stop; otherwise every control
    // of a page outside its own panes, such as the To Do filter box, would count as being in the navigation pane.
    private DependencyObject GetNavigationPaneContainer()
        => FindNamedDescendant(navigationView, "PaneContentGrid") ?? navigationView;

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static DependencyObject? FindNamedDescendant(DependencyObject parent, string name)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is FrameworkElement { Name: var childName } && childName == name)
                return child;

            if (FindNamedDescendant(child, name) is { } nested)
                return nested;
        }

        return null;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private bool FocusNavigationPane()
    {
        if (navigationView.SelectedItem is { } selectedItem &&
            navigationView.ContainerFromMenuItem(selectedItem) is DependencyObject container &&
            AccessibilityPanes.FocusElement(container))
        {
            return true;
        }

        // ContainerFromMenuItem finds only top-level entries, so a selected folder inside an account is looked up in the pane.
        if (FindSelectedNavigationItem(navigationView) is { } selectedContainer && AccessibilityPanes.FocusElement(selectedContainer))
            return true;

        return AccessibilityPanes.FocusFirst(navigationView);
    }

    [DynamicWindowsRuntimeCast(typeof(NavigationViewItem))]
    private static NavigationViewItem? FindSelectedNavigationItem(DependencyObject parent)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var index = 0; index < count; index++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, index);
            if (child is NavigationViewItem { IsSelected: true } item && AccessibilityPanes.IsShown(item))
                return item;

            if (FindSelectedNavigationItem(child) is { } nested)
                return nested;
        }

        return null;
    }

    /// <summary>"Start in the main list": focus the main list of the mode on screen once its page is laid out.</summary>
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    internal void FocusMainListForAccessibility()
    {
        if (!_accessibility.StartInMainList)
            return;

        if (InnerShellFrame.Content is FrameworkElement page and IAccessibilityPaneHost host)
            AccessibilityPanes.RunWhenLoaded(page, () => FocusListOf(host, announceEmpty: false));
    }

    // A mode switch navigates the inner frame afterwards, so the list of the new page is focused once it arrives.
    private void RequestListFocusAfterModeNavigation(WinoApplicationMode mode)
    {
        if (!_accessibility.StartInMainList)
            return;

        _isAccessibilityListFocusPending = true;
        BeginFallbackFocusHold(mode);
    }

    /// <summary>
    /// While the main list of a new mode is on its way, focus that moves on its own (the first control of the page at
    /// launch, or the pane button when the old page leaves) waits on the content frame, which has no automation peer,
    /// so a screen reader speaks nothing before the list. Keyboard and pointer input always win and end the hold.
    /// </summary>
    private void RootGettingFocusForAccessibility(UIElement sender, GettingFocusEventArgs args)
    {
        if (_holdFallbackFocusUntil == 0)
            return;

        // The window's first focus reports the keyboard as its device too, but moves programmatically and in no direction.
        var isUserMove = args.InputDevice is FocusInputDeviceKind.Mouse or FocusInputDeviceKind.Pen or FocusInputDeviceKind.Touch ||
                         args.FocusState == FocusState.Keyboard && args.Direction != FocusNavigationDirection.None;

        if (Environment.TickCount64 > _holdFallbackFocusUntil || isUserMove || IsMainListTarget(args.NewFocusedElement))
        {
            EndFallbackFocusHold();
            return;
        }

        if (ReferenceEquals(args.NewFocusedElement, InnerShellFrame))
            return;

        InnerShellFrame.IsTabStop = true;
        if (!args.TrySetNewFocusedElement(InnerShellFrame))
            args.TryCancel();
    }

    private UIElement? _focusHoldRoot;

    // The pane button sits in the window's title bar, outside the shell, so the hold listens on the window's content.
    private void AttachFallbackFocusHold()
    {
        if (_focusHoldRoot is not null || XamlRoot?.Content is not { } root)
            return;

        _focusHoldRoot = root;
        root.GettingFocus += RootGettingFocusForAccessibility;
    }

    private void DetachFallbackFocusHold()
    {
        if (_focusHoldRoot is null)
            return;

        _focusHoldRoot.GettingFocus -= RootGettingFocusForAccessibility;
        _focusHoldRoot = null;
        EndFallbackFocusHold();
    }

    private void BeginFallbackFocusHold(WinoApplicationMode mode)
    {
        if (!_accessibility.StartInMainList || mode == WinoApplicationMode.Settings)
            return;

        // A hold already running for this switch keeps the page that was on screen when it began.
        if (_holdFallbackFocusUntil == 0)
            _holdLeavingContent = InnerShellFrame.Content;

        _holdFallbackFocusUntil = Environment.TickCount64 + FallbackFocusHoldMilliseconds;
    }

    private void EndFallbackFocusHold()
    {
        _holdFallbackFocusUntil = 0;
        _holdLeavingContent = null;
        InnerShellFrame.IsTabStop = false;
    }

    [DynamicWindowsRuntimeCast(typeof(SelectorItem))]
    [DynamicWindowsRuntimeCast(typeof(Controls.Calendar.CalendarPeriodControl))]
    [DynamicWindowsRuntimeCast(typeof(Controls.Calendar.CalendarItemControl))]
    private bool IsMainListTarget(DependencyObject? element)
    {
        // Until the new page is in the frame, everything that can take focus belongs to the page that is leaving.
        if (element is null || InnerShellFrame.Content is not IAccessibilityPaneHost host || ReferenceEquals(InnerShellFrame.Content, _holdLeavingContent))
            return false;

        var isListElement = false;
        for (var current = element; current is not null && !isListElement; current = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current))
        {
            isListElement = current is SelectorItem or Controls.Calendar.CalendarPeriodControl or Controls.Calendar.CalendarItemControl;
        }

        if (!isListElement)
            return false;

        foreach (var pane in host.GetAccessibilityPanes())
        {
            if (pane.Kind == AccessibilityPaneKind.List && KeyboardFocusRecovery.IsWithin(element, pane.Container))
                return true;
        }

        return false;
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void FocusPendingListAfterNavigation(object? content)
    {
        if (!_isAccessibilityListFocusPending)
            return;

        _isAccessibilityListFocusPending = false;
        if (content is FrameworkElement page and IAccessibilityPaneHost host)
            AccessibilityPanes.RunWhenLoaded(page, () => FocusListOf(host, announceEmpty: false));
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private async void FocusListOf(IAccessibilityPaneHost host, bool announceEmpty)
    {
        try
        {
            if (host is IAccessibilityListHost listHost)
                await listHost.FocusListWhenLoadedAsync(announceEmpty);
            else
                AccessibilityPanes.FocusKind(host.GetAccessibilityPanes(), AccessibilityPaneKind.List);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The main list could not take focus.");
        }

        // A mode with nothing to list (To Do before any list exists) leaves focus waiting on the frame; it goes to the
        // first control of the page instead.
        if (_holdFallbackFocusUntil != 0 && host is DependencyObject page &&
            ReferenceEquals(KeyboardFocusRecovery.GetFocusedElement(XamlRoot), InnerShellFrame))
        {
            EndFallbackFocusHold();
            AccessibilityPanes.FocusFirst(page);
        }
    }

    private void NavigationViewPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        => _wasNavigationInvokedByPointer = true;

    private void NavigationViewPreviewKeyDown(object sender, KeyRoutedEventArgs e)
        => _wasNavigationInvokedByPointer = false;

    /// <summary>
    /// "Go to the list after choosing a folder or list": only after keyboard or UI Automation activation, which
    /// <see cref="NavigationViewItemInvokedEventArgs"/> does not tell apart from a click, so pointer presses are tracked.
    /// </summary>
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void FocusListAfterNavigationChoice(object menuItem, bool wasPointer)
    {
        if (wasPointer ||
            !_accessibility.FocusListAfterFolderChoice ||
            menuItem is not (IBaseFolderMenuItem or TaskSmartViewMenuItem or AccountTaskListMenuItem or AccountTaskListGroupMenuItem))
        {
            return;
        }

        if (InnerShellFrame.Content is FrameworkElement page and IAccessibilityPaneHost host)
            AccessibilityPanes.RunWhenLoaded(page, () => FocusListOf(host, announceEmpty: true));
    }

    /// <summary>Runs when the shell loads and each time its window is activated, so an app left open since before the launch shows it too.</summary>
    internal void AnnounceProductHuntLaunch()
    {
        if (!IsLoaded)
            return;

        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, async () =>
        {
            try
            {
                await WinoApplication.Current.Services.GetRequiredService<ProductHuntLaunchAnnouncement>().ShowIfDueAsync();
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, "The Product Hunt launch dialog could not be shown.");
            }
        });
    }

    /// <summary>The one-time offer for a user who already has the app, once the shell is on screen and unlocked.</summary>
    private void OfferAccessibilityModeOnce()
    {
        if (_isAccessibilityOfferChecked)
            return;

        _isAccessibilityOfferChecked = true;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, async () =>
        {
            try
            {
                // Closing the dialog leaves focus on the first control of the page, so the main list takes it back.
                if (await WinoApplication.Current.Services.GetRequiredService<AccessibilityModeOffer>().OfferIfNeededAsync())
                    FocusMainListForAccessibility();
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, "The Accessibility mode offer could not be shown.");
            }
        });
    }
}
