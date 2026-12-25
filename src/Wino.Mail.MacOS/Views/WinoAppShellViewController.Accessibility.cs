using AppKit;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Mail;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.MacOS.Views;

/// <summary>
/// The window-level parts of Accessibility mode (Windows WinoAppShell.Accessibility): the pane and mode keys, the main
/// list taking focus when a mode appears or the window comes back, the list after a folder chosen with Return or Space,
/// and the one-time offer. Each returns at once when its option is not in effect.
/// </summary>
public sealed partial class WinoAppShellViewController
{
    // Long enough for a mode's first page and its list to load.
    private static readonly TimeSpan PendingListFocusWindow = TimeSpan.FromSeconds(3);

    private AccessibilityBehavior? _accessibilityBehavior;
    private DateTime _listFocusPendingUntil;
    private bool _announceEmptyPending;
    private bool _isAccessibilityOfferChecked;
    private NSObject? _deminiaturizeObserver;
    private NSObject? _becomeKeyObserver;

    private AccessibilityBehavior Accessibility => _accessibilityBehavior ??= _services.GetRequiredService<AccessibilityBehavior>();

    /// <summary>Handles the keys of Accessibility mode. Returns whether the key did something.</summary>
    internal bool HandleAccessibilityShortcut(KeyboardShortcutTriggerDetails details)
    {
        if (!Accessibility.PaneAndItemKeys) return false;

        if (AccessibilityShortcuts.IsPaneAction(details.Action))
        {
            var panes = GetShellPanes();
            var focused = AccessibilityPanes.FocusedView(View.Window);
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
            if (ViewModel.CurrentMode == targetMode)
            {
                FocusMainListForAccessibility();
                return true;
            }

            RequestListFocusAfterNavigation(announceEmpty: false);
            return _navigation.ChangeApplicationMode(targetMode);
        }

        if (AccessibilityShortcuts.IsMessageAction(details.Action))
        {
            return ActiveMode == WinoApplicationMode.Mail &&
                   _child is MailListPageViewController mailList &&
                   mailList.OpenAdjacentMessageForAccessibility(details.Action == KeyboardShortcutAction.NextMessage ? 1 : -1);
        }

        return false;
    }

    /// <summary>The mode's root page on screen.</summary>
    internal NSViewController? ContentController => _child;

    /// <summary>Whether the first responder is in the composer of the reading pane, where only the pane keys work.</summary>
    internal bool IsComposerFocused(NSResponder? responder)
        => _child is MailListPageViewController mailList && mailList.IsComposerFocusedForAccessibility(responder);

    private List<AccessibilityPane> GetShellPanes()
    {
        var panes = new List<AccessibilityPane>();
        if (_sidebar is { } sidebar && _sidebarItem is { Collapsed: false })
            panes.Add(new AccessibilityPane(AccessibilityPaneKind.Navigation, sidebar.View, sidebar.FocusForAccessibility));
        if (_child is IAccessibilityPaneHost host) panes.AddRange(host.GetAccessibilityPanes());
        return panes;
    }

    /// <summary>"Start in the main list": the main list of the mode on screen takes focus once it has loaded.</summary>
    internal void FocusMainListForAccessibility()
    {
        if (!Accessibility.StartInMainList || _child is null) return;
        FocusListOf(_child, announceEmpty: false);
    }

    /// <summary>The window came back from the Dock or from the background (Windows: restored from minimized or the tray).</summary>
    internal void FocusMainListAfterRestore()
    {
        if (!Accessibility.StartInMainList) return;
        // AppKit gives the restored window its previous first responder after the restore, so the list waits for that.
        NSApplication.SharedApplication.BeginInvokeOnMainThread(FocusMainListForAccessibility);
    }

    private void RequestListFocusAfterNavigation(bool announceEmpty)
    {
        _listFocusPendingUntil = DateTime.UtcNow + PendingListFocusWindow;
        _announceEmptyPending = announceEmpty;
    }

    /// <summary>A mode's root page arrived (see <see cref="SetContentAsync"/>): its list takes focus when one was asked for.</summary>
    private void FocusPendingListAfterNavigation(NSViewController content)
    {
        if (_listFocusPendingUntil == default) return;
        var isPending = DateTime.UtcNow <= _listFocusPendingUntil;
        var announceEmpty = _announceEmptyPending;
        _listFocusPendingUntil = default;
        _announceEmptyPending = false;
        if (isPending) FocusListOf(content, announceEmpty);
    }

    private async void FocusListOf(NSViewController content, bool announceEmpty)
    {
        try
        {
            // A page that just arrived has no frame until the next layout pass, and a view without one takes no focus.
            await AccessibilityPanes.WaitAsync(() => AccessibilityPanes.IsShown(content.View), PendingListFocusWindow, () => _child != content);
            if (_child != content) return;
            content.View.LayoutSubtreeIfNeeded();
            if (content is IAccessibilityListHost listHost)
                await listHost.FocusListWhenLoadedAsync(announceEmpty);
            else if (content is IAccessibilityPaneHost paneHost && !AccessibilityPanes.FocusKind(paneHost.GetAccessibilityPanes(), AccessibilityPaneKind.List))
                AccessibilityPanes.FocusFirst(content.View);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The main list could not take focus.");
        }
    }

    /// <summary>
    /// "Go to the list after choosing a folder or list": Return or Space on a pane row. Arrow keys already open the row
    /// they reach, as clicks do, so only the explicit choice moves focus; a click never does.
    /// </summary>
    private bool FocusListAfterKeyboardChoice(IMenuItem item)
    {
        if (!Accessibility.FocusListAfterFolderChoice ||
            item is not (IBaseFolderMenuItem or TaskSmartViewMenuItem or AccountTaskListMenuItem or AccountTaskListGroupMenuItem))
            return false;

        // The row may still be loading its page; a page that arrives soon after takes the focus again.
        RequestListFocusAfterNavigation(announceEmpty: true);
        if (_child is { } content) FocusListOf(content, announceEmpty: true);
        return true;
    }

    private void AttachAccessibility(NSWindow window)
    {
        DetachAccessibility();
        _deminiaturizeObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.DidDeminiaturizeNotification, _ => FocusMainListAfterRestore(), window);
        _becomeKeyObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.DidBecomeKeyNotification, _ => ShowOneTimeDialogs(), window);
        if (window.IsKeyWindow) ShowOneTimeDialogs();
#if DEBUG
        // "a11y-state": the pane that holds the first responder and, in Mail, what the reader shows.
        MacDebugBridge.Register("a11y-state", _ =>
        {
            var panes = GetShellPanes();
            var index = AccessibilityPanes.IndexOf(panes, AccessibilityPanes.FocusedView(View.Window));
            var pane = index >= 0 ? panes[index].Kind.ToString() : "none";
            var mail = _child is MailListPageViewController list ? " " + list.AccessibilityDebugState() : string.Empty;
            return Task.FromResult($"mode={ActiveMode} pane={pane}{mail}");
        });
        // "a11y-offer": shows the screen reader offer sheet without detecting a reader; the answer is only logged.
        MacDebugBridge.Register("a11y-offer", args =>
        {
            _ = _services.GetRequiredService<Wino.Core.Domain.Interfaces.IMailDialogService>().ShowAccessibilityModeOfferAsync()
                .ContinueWith(task => Serilog.Log.Information("Screen reader options offer answered {Answer}", task.Result), TaskScheduler.Default);
            return Task.FromResult("shown");
        });
#endif
    }

    private void DetachAccessibility()
    {
        if (_deminiaturizeObserver is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(_deminiaturizeObserver); _deminiaturizeObserver.Dispose(); }
        if (_becomeKeyObserver is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(_becomeKeyObserver); _becomeKeyObserver.Dispose(); }
        _deminiaturizeObserver = null;
        _becomeKeyObserver = null;
    }

    private void ShowOneTimeDialogs()
    {
        OfferAccessibilityModeOnce();
        AnnounceProductHuntLaunch();
    }

    /// <summary>Runs on every activation, because the app can stay open from before the launch.</summary>
    private void AnnounceProductHuntLaunch() => NSApplication.SharedApplication.BeginInvokeOnMainThread(async () =>
    {
        try
        {
            await _services.GetRequiredService<ProductHuntLaunchAnnouncement>().ShowIfDueAsync();
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "The Product Hunt launch dialog could not be shown.");
        }
    });

    /// <summary>The one-time offer for a user who already has the app, once the main window is on screen and key.</summary>
    private void OfferAccessibilityModeOnce()
    {
        if (_isAccessibilityOfferChecked) return;
        _isAccessibilityOfferChecked = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                // Closing the sheet leaves focus where it was, so the main list takes it as the options start.
                if (await _services.GetRequiredService<AccessibilityModeOffer>().OfferIfNeededAsync())
                    FocusMainListForAccessibility();
            }
            catch (Exception exception)
            {
                Serilog.Log.Warning(exception, "The screen reader options offer could not be shown.");
            }
        });
    }
}
