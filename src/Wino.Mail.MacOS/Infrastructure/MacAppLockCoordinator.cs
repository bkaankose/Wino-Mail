using AppKit;
using Foundation;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Views;
using Wino.Mail.MacOS.Views.AppLock;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Shows the app lock over the main window (Windows ShellWindow ShowAppLock and AppLockServiceStateChanged, Linux
/// AppLockCoordinator). While the session is locked, or an organization keeps Wino closed until a lock is set, the main
/// window's content is covered by <see cref="AppLockOverlayView"/>: the shell's views and the toolbar are hidden, the
/// window title names no folder or account, and every other window (Settings, pop-outs, the companion) is ordered out
/// and comes back after the unlock. Closing the main window ends the lock session, so reopening it asks again.
/// </summary>
internal sealed class MacAppLockCoordinator(IAppLockService appLock, IDispatcher dispatcher, IOrganizationShellCoordinator organization)
{
    private readonly List<NSWindow> _hiddenWindows = [];
    private readonly List<NSView> _hiddenViews = [];
    private NSWindow? _mainWindow;
    private NSWindow? _lockedWindow;
    private AppLockOverlayView? _overlay;
    private NSObject? _keyObserver;
    private NSObject? _occlusionObserver;
    private NSObject? _closeObserver;
    private NSWindow? _observedWindow;
    private bool _toolbarWasVisible;
    private bool _isSetupRequired;
    private bool _started;
    private bool _stopped;
    private TaskCompletionSource? _unlock;

    /// <summary>The main window is covered: nothing from the shell may run, show or take input.</summary>
    public bool IsLocked => _overlay is not null;

    /// <summary>The organization blocks Wino until the app lock is set on this device.</summary>
    public bool IsSetupRequired => _isSetupRequired;

    internal AppLockOverlayView? Overlay => _overlay;

    /// <summary>Raised on the main thread when the cover is removed.</summary>
    public event Action? Unlocked;

    /// <summary>Main thread, once the services exist and before the first window shows mail.</summary>
    public void Start(NSWindow? mainWindow)
    {
        if (_started) return;
        _started = true;
        _mainWindow = mainWindow;
        appLock.StateChanged += AppLockStateChanged;
        _keyObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.DidBecomeKeyNotification, WindowBecameKey);
        // A window ordered in while Wino is not the active app never becomes key; it does change its occlusion.
        _occlusionObserver = NSNotificationCenter.DefaultCenter.AddObserver(new NSString("NSWindowDidChangeOcclusionStateNotification"), WindowBecameKey);
        WindowChanged(mainWindow);
    }

    public void Stop()
    {
        _stopped = true;
        appLock.StateChanged -= AppLockStateChanged;
        if (_keyObserver is not null) NSNotificationCenter.DefaultCenter.RemoveObserver(_keyObserver);
        if (_occlusionObserver is not null) NSNotificationCenter.DefaultCenter.RemoveObserver(_occlusionObserver);
        _keyObserver = null;
        _occlusionObserver = null;
        ObserveClose(null);
        _unlock?.TrySetCanceled();
    }

    /// <summary>
    /// The main window was created or replaced (Welcome to shell) or its content controller changed. A new window
    /// decides again whether the organization keeps it closed until the lock is set, as each Windows shell window does.
    /// </summary>
    public void WindowChanged(NSWindow? window)
    {
        if (!_started || _stopped) return;
        _mainWindow = window;
        if (!ReferenceEquals(window, _observedWindow))
        {
            ObserveClose(window);
            _isSetupRequired = !appLock.IsLocked && organization.IsAppLockSetupRequired;
        }
        Apply();
    }

    /// <summary>Re-checks the organization's requirement; the setup cover lifts once the lock is set or the rule is gone.</summary>
    public void OrganizationStateChanged()
    {
        if (!_started || _stopped || !_isSetupRequired || organization.IsAppLockSetupRequired) return;
        _isSetupRequired = false;
        Apply();
    }

    /// <summary>Completes at once when unlocked; otherwise when the cover is removed.</summary>
    public Task WhenUnlockedAsync()
    {
        if (!IsLocked) return Task.CompletedTask;
        _unlock ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _unlock.Task;
    }

    private void AppLockStateChanged(object? sender, EventArgs args) => _ = dispatcher.ExecuteOnUIThread(() =>
    {
        if (_stopped) return;
        if (_isSetupRequired && !organization.IsAppLockSetupRequired) _isSetupRequired = false;
        Apply();
    });

    private void Apply()
    {
        var window = _mainWindow;
        var wantsSetup = _isSetupRequired;
        var wantsLock = wantsSetup || appLock.IsLocked;
        if (!wantsLock || window is null)
        {
            if (_overlay is not null) Remove();
            return;
        }

        // The right cover is already on the current content view.
        if (_overlay is not null && ReferenceEquals(_lockedWindow, window) && _overlay.IsSetup == wantsSetup
            && ReferenceEquals(_overlay.Superview, window.ContentView))
            return;

        var wasLocked = _overlay is not null;
        if (wasLocked) RemoveCover();
        Cover(window, wantsSetup);
        if (!wasLocked)
        {
            Serilog.Log.Information(wantsSetup ? "App lock: the organization keeps Wino closed until a lock is set." : "App lock: the session is locked.");
            HideOtherWindows(window);
        }
    }

    private void Cover(NSWindow window, bool setup)
    {
        if (window.ContentView is not { } content) return;
        var current = organization.Current;
        var overlay = setup
            ? AppLockOverlayView.CreateSetup(appLock, dispatcher, current.OrganizationName, current.SupportContactText, organization.SignOutFromAppLockSetupAsync)
            : AppLockOverlayView.CreateUnlock(appLock, dispatcher);
        overlay.Unlocked += Apply;

        foreach (var view in content.Subviews)
        {
            if (view.Hidden) continue;
            view.Hidden = true;
            _hiddenViews.Add(view);
        }
        content.AddSubview(overlay);
        WinoLayoutFill(overlay, content);

        if (window.Toolbar is { } toolbar)
        {
            _toolbarWasVisible = toolbar.Visible;
            toolbar.Visible = false;
        }
        _lockedWindow = window;
        _overlay = overlay;
        SetShellLocked(window, true);
        if (window.IsKeyWindow) overlay.FocusEntry();
    }

    private static void WinoLayoutFill(NSView child, NSView parent)
    {
        NSLayoutConstraint.ActivateConstraints(
        [
            child.TopAnchor.ConstraintEqualTo(parent.TopAnchor),
            child.LeadingAnchor.ConstraintEqualTo(parent.LeadingAnchor),
            child.TrailingAnchor.ConstraintEqualTo(parent.TrailingAnchor),
            child.BottomAnchor.ConstraintEqualTo(parent.BottomAnchor)
        ]);
    }

    private void RemoveCover()
    {
        if (_overlay is { } overlay)
        {
            overlay.Unlocked -= Apply;
            overlay.RemoveFromSuperview();
            overlay.Dispose();
        }
        _overlay = null;
        foreach (var view in _hiddenViews) view.Hidden = false;
        _hiddenViews.Clear();
        if (_lockedWindow is { } window)
        {
            if (window.Toolbar is { } toolbar) toolbar.Visible = _toolbarWasVisible;
            SetShellLocked(window, false);
        }
        _lockedWindow = null;
    }

    private void Remove()
    {
        var window = _lockedWindow;
        RemoveCover();
        Serilog.Log.Information("App lock: the session is unlocked.");
        // Parents first, so a sheet comes back over its window.
        foreach (var hidden in _hiddenWindows.OrderBy(static window => window.SheetParent is null ? 0 : 1)) hidden.OrderFront(null);
        _hiddenWindows.Clear();
        window?.MakeKeyAndOrderFront(null);
        var unlock = _unlock;
        _unlock = null;
        unlock?.TrySetResult();
        Unlocked?.Invoke();
    }

    private static void SetShellLocked(NSWindow window, bool locked)
    {
        if (window.ContentViewController is WinoAppShellViewController shell) shell.IsAppLocked = locked;
        else if (locked)
        {
            window.Title = "Wino Mail";
            window.Subtitle = string.Empty;
        }
    }

    private void HideOtherWindows(NSWindow main)
    {
        foreach (var window in NSApplication.SharedApplication.DangerousWindows)
        {
            if (ReferenceEquals(window, main) || !window.IsVisible || ReferenceEquals(window.SheetParent, main) || !IsContentWindow(window)) continue;
            window.OrderOut(null);
            _hiddenWindows.Add(window);
        }
    }

    // Menus, tooltips and the status item are not windows a user reads mail in; every titled or companion window is.
    private static bool IsContentWindow(NSWindow window)
        => window.StyleMask.HasFlag(NSWindowStyle.Titled) || window.Level == NSWindowLevel.Floating || window.ContentViewController is not null;

    /// <summary>A window opened while locked (Settings, a pop-out, the companion) waits for the unlock.</summary>
    private void WindowBecameKey(NSNotification notification)
    {
        if (_overlay is null || notification.Object is not NSWindow window || _lockedWindow is not { } main) return;
        if (ReferenceEquals(window, main))
        {
            if (window.IsKeyWindow) _overlay.FocusEntry();
            return;
        }
        if (!window.IsVisible || ReferenceEquals(window.SheetParent, main) || !IsContentWindow(window)) return;
        var wasKey = window.IsKeyWindow;
        window.OrderOut(null);
        if (!_hiddenWindows.Contains(window)) _hiddenWindows.Add(window);
        if (wasKey) main.MakeKeyAndOrderFront(null);
    }

    private void ObserveClose(NSWindow? window)
    {
        if (_closeObserver is not null) NSNotificationCenter.DefaultCenter.RemoveObserver(_closeObserver);
        _closeObserver = null;
        _observedWindow = window;
        if (window is null) return;
        // The lock session lasts as long as the main window, also when it closes to the menu bar; the next one asks again.
        _closeObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => appLock.LockSession(), window);
    }
}
