#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Navigation;
using Wino.Mail.WinUI.Services;
using Wino.Mail.WinUI.Views;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Mail.WinUI.Views.Mail;

namespace Wino.Mail.WinUI.Services;

public class NavigationService : INavigationService, IShellWindowNavigation
{
    private const string AppModeTitleKey = "AppModeTitle";

    private readonly IDispatcher _dispatcher;
    private readonly IWinoWindowManager _windowManager;
    private readonly ShellWindowRegistry _shellWindows;
    private readonly IConfigurationService _configurationService;
    private readonly WindowsShellPreferences _shellPreferences;
    private readonly NavigationReentryRuleSet _reentryRules;
    private readonly IAppLockService _appLockService;

    public NavigationService(IDispatcher dispatcher,
                             IWinoWindowManager windowManager,
                             ShellWindowRegistry shellWindows,
                             IConfigurationService configurationService,
                             WindowsShellPreferences shellPreferences,
                             IEnumerable<INavigationReentryRule> reentryRules,
                             IAppLockService appLockService)
    {
        _dispatcher = dispatcher;
        _windowManager = windowManager;
        _shellWindows = shellWindows;
        _configurationService = configurationService;
        _shellPreferences = shellPreferences;
        _reentryRules = new NavigationReentryRuleSet(reentryRules);
        _appLockService = appLockService;
    }

    /// <summary>
    /// Backstop for the shell window's unlock gate: nothing replaces the lock page until the session is unlocked,
    /// whichever caller asks for a mode or a page.
    /// </summary>
    private bool IsShowingAppLock(Frame? shellFrame)
        => shellFrame?.Content is AppLockScreenPage && _appLockService.IsLocked;

    public Type? GetPageType(WinoPage winoPage) => NavigationRouteTable.GetPageType(winoPage);

    #region Thread marshalling

    private bool IsOnNavigationThread()
        => _dispatcher is WinUIDispatcher winUiDispatcher && winUiDispatcher.HasThreadAccess;

    private T ExecuteOnNavigationThread<T>(Func<T> action)
    {
        if (IsOnNavigationThread())
            return action();

        T result = default!;
        _dispatcher.ExecuteOnUIThread(() => result = action()).GetAwaiter().GetResult();
        return result;
    }

    private Task<bool> ExecuteOnNavigationThreadAsync(Func<Task<bool>> action)
    {
        if (IsOnNavigationThread())
            return action();

        var completionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = _dispatcher.ExecuteOnUIThread(async () =>
        {
            try
            {
                completionSource.TrySetResult(await action());
            }
            catch (Exception exception)
            {
                completionSource.TrySetException(exception);
            }
        });

        return completionSource.Task;
    }

    #endregion

    #region Frame resolution

    private Frame? GetWindowShellFrame(WinoWindowKind windowKind)
        => (_windowManager.GetWindow(windowKind) as IWinoFrameProvider)?.GetFrame(NavigationReferenceFrame.ShellFrame);

    private static Frame? GetShellContentFrame(ShellWindow? window, NavigationReferenceFrame frameType)
        => (window?.GetMainFrame().Content as IWinoFrameProvider)?.GetFrame(frameType);

    private static Frame? GetInnerShellFrame(ShellWindow? window)
        => GetShellContentFrame(window, NavigationReferenceFrame.InnerShellFrame);

    private static IShellMenuSink? GetShellMenuSink(ShellWindow window)
        => window.GetMainFrame().Content as IShellMenuSink;

    #endregion

    #region Application mode

    public bool ChangeApplicationMode(WinoApplicationMode mode)
        => ExecuteOnNavigationThread(() => ActivateModeOnCurrentShell(mode, null));

    public bool ChangeApplicationMode(WinoApplicationMode mode, ShellModeActivationContext activationContext)
        => ExecuteOnNavigationThread(() => ActivateModeOnCurrentShell(mode, activationContext));

    public bool ParkShell()
        => ExecuteOnNavigationThread(ParkShellInternal);

    public bool RestoreShell(WinoApplicationMode mode)
        => ExecuteOnNavigationThread(() => RestoreShellInternal(mode, null));

    public bool RestoreShell(WinoApplicationMode mode, ShellModeActivationContext activationContext)
        => ExecuteOnNavigationThread(() => RestoreShellInternal(mode, activationContext));

    public bool ActivateMode(ShellWindow window, WinoApplicationMode mode, ShellModeActivationContext? activationContext)
        => ExecuteOnNavigationThread(() => ActivateModeInternal(window, mode, activationContext));

    private bool ActivateModeOnCurrentShell(WinoApplicationMode mode, ShellModeActivationContext? activationContext)
        => _shellWindows.Current is { } window && ActivateModeInternal(window, mode, activationContext);

    private bool RestoreShellInternal(WinoApplicationMode mode, ShellModeActivationContext? activationContext)
        => (_shellWindows.Find(mode) ?? _shellWindows.Current) is { } window && ActivateModeInternal(window, mode, activationContext);

    private bool ParkShellInternal()
    {
        if (_shellWindows.Current is not { } window)
            return false;

        var coreFrame = window.GetMainFrame();

        if (coreFrame.Content is IdlePage or AppLockScreenPage)
            return true;

        window.State.PendingInnerShellTransition = null;
        window.State.PendingNavigationResult = null;
        window.State.IsReadingMail = false;
        window.State.IsEventDetailsVisible = false;
        window.State.CoreWindowTitle = string.Empty;

        if (coreFrame.Content is WinoAppShell shellPage)
        {
            shellPage.PrepareForWindowClose();
        }

        WindowCleanupHelper.ClearNavigationStack(coreFrame);

        return coreFrame.Navigate(typeof(IdlePage), null, new SuppressNavigationTransitionInfo());
    }

    private bool ActivateModeInternal(ShellWindow window,
                                      WinoApplicationMode mode,
                                      ShellModeActivationContext? activationContext)
    {
        // One window per mode: a mode another window shows is focused there, and this window stays as it is.
        if (_shellWindows.Find(mode) is { } owner && !ReferenceEquals(owner, window))
        {
            if (activationContext?.Parameter is { } parameter)
            {
                var forwardedContext = new ShellModeActivationContext
                {
                    IsInitialActivation = false,
                    SuppressStartupFlows = activationContext.SuppressStartupFlows,
                    Parameter = parameter
                };

                _ = owner.RunWhenUnlockedAsync(() => ActivateModeInternal(owner, mode, forwardedContext));
            }

            _windowManager.ActivateWindow(owner);
            return true;
        }

        if (ShouldOpenInOwnWindow(window, mode))
        {
            _ = OpenInOwnWindowAsync(mode, activationContext);
            return true;
        }

        var title = GetApplicationModeTitle(mode);
        window.State.Mode = mode;
        window.State.AppModeTitle = title;
        _configurationService.Set(AppModeTitleKey, title);

        var coreFrame = window.GetMainFrame();

        if (IsShowingAppLock(coreFrame)) return false;

        var isInitialShellNavigation = coreFrame.Content is not IShellHost;
        var displayedMode = (coreFrame.Content as WinoAppShell)?.ActiveMode;

        // Re-activating the mode already on screen only forwards the parameter.
        if (coreFrame.Content is IShellHost activeShell && activeShell.HasShellContent && displayedMode == mode)
        {
            if (activationContext?.Parameter != null)
            {
                activeShell.ActivateMode(mode, new ShellModeActivationContext
                {
                    IsInitialActivation = false,
                    SuppressStartupFlows = activationContext.SuppressStartupFlows,
                    Parameter = activationContext.Parameter
                });
            }

            return true;
        }

        window.State.PendingInnerShellTransition = isInitialShellNavigation || displayedMode is not { } previousMode
            ? null
            : GetApplicationModeTransitionInfo(previousMode, mode);

        // The subtitle belongs to whatever the previous mode was showing. Modes set their
        // own once their content lands.
        window.State.CoreWindowTitle = string.Empty;

        // Release the outgoing menu before anything else so the navigation view drops its
        // item containers while the collections behind them are still alive.
        GetShellMenuSink(window)?.SetShellMenu(null);

        if (coreFrame.Content is not IShellHost)
        {
            WindowCleanupHelper.ClearNavigationStack(coreFrame);
            coreFrame.Navigate(typeof(WinoAppShell), null, new SuppressNavigationTransitionInfo());
        }
        else
        {
            // Tear down the previous mode's pages. Mode roots are rebuilt on the next visit,
            // except a page the frame retains (the calendar), which is only prepared for close.
            WindowCleanupHelper.ReleaseModeContent(GetInnerShellFrame(window));
        }

        if (coreFrame.Content is IShellHost shell)
        {
            shell.ActivateMode(mode, new ShellModeActivationContext
            {
                IsInitialActivation = isInitialShellNavigation,
                SuppressStartupFlows = activationContext?.SuppressStartupFlows ?? false,
                Parameter = activationContext?.Parameter
            });

            return true;
        }

        window.State.PendingInnerShellTransition = null;
        return true;
    }

    /// <summary>
    /// With separate mode windows a window that shows a mode keeps it. A new window and a window that shows Settings
    /// take the mode in place.
    /// </summary>
    private bool ShouldOpenInOwnWindow(ShellWindow window, WinoApplicationMode mode)
        => _shellPreferences.IsSeparateModeWindowsEnabled &&
           mode != WinoApplicationMode.Settings &&
           (window.GetMainFrame().Content as WinoAppShell)?.ActiveMode is { } displayedMode &&
           displayedMode != mode &&
           displayedMode != WinoApplicationMode.Settings;

    // The new window claims its mode and loads its shell before the first await, so a page navigation right after a
    // mode change finds it.
    private static async Task OpenInOwnWindowAsync(WinoApplicationMode mode, ShellModeActivationContext? activationContext)
    {
        try
        {
            await ((App)Application.Current).OpenModeInOwnWindowAsync(mode, activationContext);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Could not open {Mode} in its own window.", mode);
        }
    }

    internal static string GetApplicationModeTitle(WinoApplicationMode mode)
        => mode switch
        {
            WinoApplicationMode.Calendar => Wino.NotificationHost.Contracts.ReleaseIdentity.Current.DisplayNames["Calendar"],
            WinoApplicationMode.Contacts => Wino.NotificationHost.Contracts.ReleaseIdentity.Current.DisplayNames["People"],
            WinoApplicationMode.Tasks => Wino.NotificationHost.Contracts.ReleaseIdentity.Current.DisplayNames["Tasks"],
            WinoApplicationMode.Settings => Wino.NotificationHost.Contracts.ReleaseIdentity.Current.Distribution switch
            {
                "Beta" => "Wino Settings Beta",
                "Debug" => "Wino Settings (Debug)",
                _ => "Wino Settings"
            },
            _ => Wino.NotificationHost.Contracts.ReleaseIdentity.Current.MailDisplayName
        };

    private static NavigationTransitionInfo GetApplicationModeTransitionInfo(WinoApplicationMode currentMode, WinoApplicationMode targetMode)
        => new SlideNavigationTransitionInfo
        {
            Effect = IsNextMode(currentMode, targetMode)
                ? SlideNavigationTransitionEffect.FromRight
                : SlideNavigationTransitionEffect.FromLeft
        };

    private static bool IsNextMode(WinoApplicationMode currentMode, WinoApplicationMode targetMode)
        => currentMode switch
        {
            WinoApplicationMode.Mail => targetMode == WinoApplicationMode.Calendar,
            WinoApplicationMode.Calendar => targetMode == WinoApplicationMode.Contacts,
            WinoApplicationMode.Contacts => targetMode == WinoApplicationMode.Tasks,
            WinoApplicationMode.Tasks => targetMode == WinoApplicationMode.Settings,
            WinoApplicationMode.Settings => targetMode == WinoApplicationMode.Mail,
            _ => false
        };

    #endregion

    #region Forward navigation

    public bool Navigate(WinoPage page,
                         object? parameter = null,
                         NavigationReferenceFrame? frame = null,
                         NavigationTransitionType transition = NavigationTransitionType.None)
        => ExecuteOnNavigationThread(() => NavigateInternal(page, parameter, frame, transition));

    private bool NavigateInternal(WinoPage page,
                                  object? parameter,
                                  NavigationReferenceFrame? requestedFrame,
                                  NavigationTransitionType transition)
    {
        // Settings pages are reached by activating Settings mode, never by navigating the
        // inner frame straight to them; the settings page owns its own breadcrumb frame.
        if (TryGetSettingsActivationTarget(page, parameter, out var settingsTarget))
        {
            if (_shellWindows.Find(WinoApplicationMode.Settings) is not { } settingsWindow)
            {
                return ActivateModeOnCurrentShell(WinoApplicationMode.Settings, new ShellModeActivationContext
                {
                    Parameter = settingsTarget
                });
            }

            // The settings page on screen would suppress a re-navigation to itself, so it
            // moves its own breadcrumb frame to the requested root page instead.
            if (GetInnerShellFrame(settingsWindow)?.Content is SettingsPage activeSettingsPage)
            {
                if (!ReferenceEquals(settingsWindow, _shellWindows.Current))
                    _windowManager.ActivateWindow(settingsWindow);

                activeSettingsPage.NavigateToActivationTarget(settingsTarget);
                return true;
            }

            page = WinoPage.SettingsPage;
            parameter = settingsTarget;
        }

        var route = NavigationRouteTable.Find(page);
        if (route == null) return false;

        // A mode's pages open in the window that shows the mode. Routed navigation never switches or focuses a window.
        var window = route.Mode is { } routeMode
            ? _shellWindows.Find(routeMode)
            : route.Kind == RouteKind.Rendering
                ? _shellWindows.Find(WinoApplicationMode.Mail)
                : _shellWindows.Current;

        var targetFrameType = requestedFrame ?? route.Frame;
        var innerShellFrame = GetInnerShellFrame(window);

        // The account setup wizard takes over the inner shell when one exists, and owns the
        // welcome window's root frame when it does not.
        if (route.Kind == RouteKind.Standalone || targetFrameType == NavigationReferenceFrame.ShellFrame)
        {
            if (innerShellFrame == null)
                return NavigateStandalone(route, parameter, transition);

            targetFrameType = NavigationReferenceFrame.InnerShellFrame;
        }

        if (window == null) return false;

        var currentMode = window.State.Mode;
        if (!route.IsAllowedIn(currentMode)) return false;

        var frame = targetFrameType == NavigationReferenceFrame.InnerShellFrame
            ? innerShellFrame
            : GetShellContentFrame(window, targetFrameType);

        if (frame == null) return false;

        var context = new NavigationContext
        {
            Page = page,
            Route = route,
            Frame = frame,
            Mode = currentMode,
            Parameter = parameter
        };

        var decision = _reentryRules.Evaluate(context);

        switch (decision.Action)
        {
            case ReentryAction.Suppress:
                return true;

            case ReentryAction.HandleInPlace:
                _ = decision.Callback!();
                return true;

            case ReentryAction.ReuseBackStackEntry:
                frame.GoBack();
                SyncModeStateFromContent(window, frame);
                PublishShellMenuForContent(window, frame);
                window.State.PendingNavigationResult = null;
                _ = decision.Callback!();
                return true;
        }

        return NavigateFrame(window, frame, route, parameter, transition, targetFrameType);
    }

    private bool NavigateStandalone(NavigationRoute route, object? parameter, NavigationTransitionType transition)
    {
        var shellFrame = GetWindowShellFrame(WinoWindowKind.Welcome)
                         ?? _shellWindows.Current?.GetMainFrame();

        if (IsShowingAppLock(shellFrame))
            return false;

        return shellFrame?.Navigate(route.PageType, parameter, GetNavigationTransitionInfo(transition)) == true;
    }

    private static bool NavigateFrame(ShellWindow window,
                                      Frame frame,
                                      NavigationRoute route,
                                      object? parameter,
                                      NavigationTransitionType transition,
                                      NavigationReferenceFrame targetFrameType)
    {
        var isInnerShellNavigation = targetFrameType == NavigationReferenceFrame.InnerShellFrame;

        if (isInnerShellNavigation)
        {
            PruneInnerShellBackStackForMode(frame, window.State.Mode);
        }

        var transitionInfo = isInnerShellNavigation
            ? ConsumeInnerShellTransitionOrDefault(window, transition)
            : GetNavigationTransitionInfo(transition);

        if (!frame.Navigate(route.PageType, parameter, transitionInfo))
            return false;

        if (isInnerShellNavigation)
        {
            // Only detail pages contribute to the inner back stack. Anything else replaces
            // the mode's content, so the stack is reset behind it.
            if (route.Kind != RouteKind.Detail)
            {
                WindowCleanupHelper.ClearNavigationStack(frame);
            }

            PublishShellMenuForContent(window, frame);
        }

        SyncModeStateFromContent(window, frame, route);

        return true;
    }

    private static NavigationTransitionInfo ConsumeInnerShellTransitionOrDefault(ShellWindow window, NavigationTransitionType transition)
    {
        if (window.State.PendingInnerShellTransition is { } transitionInfo)
        {
            window.State.PendingInnerShellTransition = null;
            return transitionInfo;
        }

        return GetNavigationTransitionInfo(transition);
    }

    private static bool TryGetSettingsActivationTarget(WinoPage page, object? parameter, out object settingsTarget)
    {
        settingsTarget = WinoPage.SettingOptionsPage;

        if (page == WinoPage.SettingsPage)
        {
            settingsTarget = parameter switch
            {
                SettingsPageActivationContext activationContext => activationContext,
                WinoPage targetPage => targetPage,
                _ => WinoPage.SettingOptionsPage
            };
            return true;
        }

        var route = NavigationRouteTable.Find(page);

        if (route is not { Kind: RouteKind.Hosted, Mode: WinoApplicationMode.Settings })
            return false;

        settingsTarget = SettingsNavigationInfoProvider.GetRootPage(page);
        return true;
    }

    #endregion

    #region Back navigation

    public bool CanGoBack()
        => ExecuteOnNavigationThread(() => _shellWindows.Current is { } window && CanGoBackInternal(window));

    public bool CanGoBack(ShellWindow window)
        => ExecuteOnNavigationThread(() => CanGoBackInternal(window));

    public void SetNavigationResult(NavigationResult result)
    {
        if (_shellWindows.Current is { } window)
            window.State.PendingNavigationResult = result;
    }

    public void GoBack(NavigationTransitionEffect slideEffect = NavigationTransitionEffect.FromRight)
        => _ = GoBackAsync(slideEffect);

    public Task<bool> GoBackAsync(NavigationTransitionEffect slideEffect = NavigationTransitionEffect.FromRight)
        => ExecuteOnNavigationThreadAsync(() => _shellWindows.Current is { } window
            ? GoBackInternalAsync(window, slideEffect)
            : Task.FromResult(false));

    public Task<bool> GoBackAsync(ShellWindow window, NavigationTransitionEffect effect)
        => ExecuteOnNavigationThreadAsync(() => GoBackInternalAsync(window, effect));

    private static bool CanGoBackInternal(ShellWindow window)
    {
        var innerShellFrame = GetInnerShellFrame(window);

        if (innerShellFrame == null)
            return false;

        if (innerShellFrame.Content is IInnerNavigationHost innerHost && innerHost.CanNavigateBack)
            return true;

        return HasModeScopedBackStack(innerShellFrame, window.State.Mode);
    }

    private static async Task<bool> GoBackInternalAsync(ShellWindow window, NavigationTransitionEffect slideEffect)
    {
        var innerShellFrame = GetInnerShellFrame(window);

        if (innerShellFrame == null)
            return false;

        // The page on screen may refuse to leave, for example while it holds unsaved edits.
        if (innerShellFrame.Content is BasePage currentPage &&
            currentPage.AssociatedViewModel is IConfirmBackNavigation confirmBackNavigation &&
            !await confirmBackNavigation.CanNavigateBackAsync())
        {
            window.State.PendingNavigationResult = null;
            return false;
        }

        // Pages that navigate inside themselves consume the request first.
        if (innerShellFrame.Content is IInnerNavigationHost innerHost &&
            innerHost.CanNavigateBack &&
            await innerHost.NavigateBackAsync(slideEffect))
        {
            return true;
        }

        PruneInnerShellBackStackForMode(innerShellFrame, window.State.Mode);

        if (innerShellFrame.CanGoBack)
        {
            // Captured before the pop: this is the parameter the destination is restored with.
            var destinationParameter = innerShellFrame.BackStack[^1].Parameter;

            innerShellFrame.GoBack();
            CompleteBackNavigation(window, innerShellFrame, destinationParameter);
            return true;
        }

        return TryReturnToModeRoot(window, innerShellFrame);
    }

    /// <summary>
    /// Safety net for a mode whose detail page survived a back stack prune: put the mode
    /// root back on screen rather than leaving a detail page with nowhere to return to.
    /// </summary>
    private static bool TryReturnToModeRoot(ShellWindow window, Frame innerShellFrame)
    {
        var currentRoute = NavigationRouteTable.Find(innerShellFrame.Content?.GetType());

        if (currentRoute == null || currentRoute.Kind == RouteKind.ModeRoot)
            return false;

        var modeRoot = GetModeRoot(window.State.Mode);

        if (modeRoot == null)
            return false;

        var resetParameter = GetModeRootResetParameter(modeRoot);

        if (!innerShellFrame.Navigate(modeRoot.PageType, resetParameter, new SuppressNavigationTransitionInfo()))
            return false;

        WindowCleanupHelper.ClearNavigationStack(innerShellFrame);
        CompleteBackNavigation(window, innerShellFrame, resetParameter);
        return true;
    }

    private static void CompleteBackNavigation(ShellWindow window, Frame innerShellFrame, object? destinationParameter)
    {
        SyncModeStateFromContent(window, innerShellFrame);
        PublishShellMenuForContent(window, innerShellFrame);
        DeliverPendingNavigationResult(window, innerShellFrame, destinationParameter);
    }

    private static void DeliverPendingNavigationResult(ShellWindow window, Frame innerShellFrame, object? destinationParameter)
    {
        var result = window.State.PendingNavigationResult;
        window.State.PendingNavigationResult = null;

        if (innerShellFrame.Content is BasePage page &&
            page.AssociatedViewModel is IBackNavigationAware backNavigationAware)
        {
            backNavigationAware.OnNavigatedBack(destinationParameter, result);
        }
    }

    private static NavigationRoute? GetModeRoot(WinoApplicationMode mode)
    {
        foreach (var route in NavigationRouteTable.All)
        {
            if (route.Kind == RouteKind.ModeRoot && route.Mode == mode)
                return route;
        }

        return null;
    }

    private static object? GetModeRootResetParameter(NavigationRoute modeRoot)
        => modeRoot.Page == WinoPage.CalendarPage
            ? new Core.Domain.Models.Calendar.CalendarPageNavigationArgs { RequestDefaultNavigation = true }
            : null;

    private static bool HasModeScopedBackStack(Frame innerShellFrame, WinoApplicationMode mode)
    {
        for (int i = innerShellFrame.BackStack.Count - 1; i >= 0; i--)
        {
            if (NavigationRouteTable.IsAllowedIn(mode, innerShellFrame.BackStack[i].SourcePageType))
                return true;
        }

        return false;
    }

    private static void PruneInnerShellBackStackForMode(Frame frame, WinoApplicationMode mode)
    {
        for (int i = frame.BackStack.Count - 1; i >= 0; i--)
        {
            if (!NavigationRouteTable.IsAllowedIn(mode, frame.BackStack[i].SourcePageType))
            {
                frame.BackStack.RemoveAt(i);
            }
        }
    }

    #endregion

    #region Shell state

    private static void PublishShellMenuForContent(ShellWindow window, Frame innerShellFrame)
    {
        // Detail pages keep the menu their mode root published, so drilling into one does
        // not blank the navigation pane.
        if (innerShellFrame.Content is not BasePage page ||
            page.AssociatedViewModel is not IShellMenuOwner { ShellMenuProvider: not null } menuOwner)
        {
            return;
        }

        GetShellMenuSink(window)?.SetShellMenu(menuOwner.ShellMenuProvider);
    }

    private static void SyncModeStateFromContent(ShellWindow window, Frame frame, NavigationRoute? route = null)
    {
        route ??= NavigationRouteTable.Find(frame.Content?.GetType());

        if (route == null)
            return;

        // Both flags are derived from the route rather than from a hard-coded page list, so
        // a new reading pane or calendar detail page picks them up for free.
        window.State.IsReadingMail = route is { Kind: RouteKind.Rendering, Mode: WinoApplicationMode.Mail };
        window.State.IsEventDetailsVisible = route is { Kind: RouteKind.Detail, Mode: WinoApplicationMode.Calendar };
    }

    #endregion

    private static NavigationTransitionInfo GetNavigationTransitionInfo(NavigationTransitionType transition)
    {
        return transition switch
        {
            NavigationTransitionType.DrillIn => new DrillInNavigationTransitionInfo(),
            NavigationTransitionType.Entrance => new EntranceNavigationTransitionInfo(),
            _ => new SuppressNavigationTransitionInfo(),
        };
    }
}
