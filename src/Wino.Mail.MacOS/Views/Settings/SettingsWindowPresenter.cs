using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Owns the Settings window and its in-window history. Every page in the window is a fresh
/// controller (transient ViewModels, as on Windows); back and forward recreate the page with its
/// original parameter. Swaps are serialized; the outgoing page is released after the new page is
/// on screen so a slow release never blocks the window.
/// </summary>
public sealed class SettingsWindowPresenter : ISettingsWindowPresenter, IRecipient<LanguageChanged>, IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<SettingsRootNavigationRequested>
{
    private sealed record Entry(WinoPage Page, object? Parameter);

    private readonly IServiceProvider _services;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly MacPageRegistry _registry;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<Entry> _back = new();
    private readonly List<Entry> _forward = new();
    private SettingsWindowController? _window;
    private Entry? _current;
    private NSViewController? _currentController;
    private volatile bool _isActive;
    private volatile bool _isVisible;
    private volatile int _backCount;
    private bool _stopping;
    private bool? _lastCanAccessIntelligence;

    public SettingsWindowPresenter(IServiceProvider services, IDispatcher dispatcher, IWinoLogger logger, MacPageRegistry registry)
    {
        _services = services;
        _dispatcher = dispatcher;
        _logger = logger;
        _registry = registry;
        var entitlement = services.GetService<IWinoAccountIntelligenceSnapshotService>();
        _lastCanAccessIntelligence = entitlement?.CurrentEntitlement?.CanAccessSurfaces ?? false;
        WeakReferenceMessenger.Default.Register<LanguageChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceEntitlementChanged>(this);
        WeakReferenceMessenger.Default.Register<SettingsRootNavigationRequested>(this);
    }

    public async Task ShowAsync(WinoPage? page = null, object? parameter = null)
    {
        if (_stopping) return;
        await _dispatcher.ExecuteOnUIThread(() =>
        {
            EnsureWindow().Present();
            _isVisible = true;
        });

        // The settings root with a page parameter is a deep link (the reader's Manage sender rules).
        if (page is WinoPage.SettingOptionsPage or WinoPage.SettingsPage && parameter is WinoPage deepLink
            && deepLink is not (WinoPage.SettingOptionsPage or WinoPage.SettingsPage))
        {
            page = deepLink;
            parameter = null;
        }

        if (page is null || page is WinoPage.SettingOptionsPage or WinoPage.SettingsPage)
        {
            if (_current is null) await NavigateAsync(new Entry(SettingsPageCatalog.DefaultPage, null), NavigationMode.New);
            return;
        }

        var target = new Entry(page.Value, parameter);
        if (_current is { } current && current.Page == target.Page)
        {
            // An open page that accepts the parameter handles it in place (the checkout return on Wino Account).
            if (parameter is not null && _currentController is ISettingsPageParameterReceiver receiver)
            {
                try
                {
                    if (await receiver.ReceiveParameterAsync(parameter)) return;
                }
                catch (Exception exception) { _logger.CaptureException(exception, nameof(SettingsWindowPresenter)); }
            }

            if (Equals(current.Parameter, target.Parameter)) return;
        }
        await NavigateAsync(target, NavigationMode.New);
    }

    public bool TryGoBack()
    {
        if (_stopping || !_isVisible || !_isActive || _backCount == 0) return false;
        // Page-initiated back (BackBreadcrumNavigationRequested after Save, Delete or Cancel): the page
        // already decided, so it is not asked again (Windows passes confirmationAlreadyHandled).
        _ = ObserveAsync(NavigateAsync(null, NavigationMode.Back));
        return true;
    }

    public async Task GoBackAsync()
    {
        if (await ConfirmLeaveAsync()) await NavigateAsync(null, NavigationMode.Back);
    }

    public async Task GoForwardAsync()
    {
        if (await ConfirmLeaveAsync()) await NavigateAsync(null, NavigationMode.Forward);
    }

    // ---- Leaving a page that asks first (Windows SettingsPage consults IConfirmBackNavigation) ----

    private bool _closeConfirmed;

    private IConfirmBackNavigation? CurrentConfirmation()
        => (_currentController as IViewModelHost)?.AssociatedViewModel as IConfirmBackNavigation;

    /// <summary>Asks the current page, outside the navigation gate, whether it may be left.</summary>
    private async Task<bool> ConfirmLeaveAsync()
    {
        IConfirmBackNavigation? confirm = null;
        await _dispatcher.ExecuteOnUIThread(() => confirm = CurrentConfirmation());
        return confirm is null || await confirm.CanNavigateBackAsync();
    }

    private async Task LeaveToSidebarPageAsync(WinoPage page)
    {
        if (await ConfirmLeaveAsync())
        {
            await NavigateAsync(new Entry(page, null), NavigationMode.New);
            return;
        }
        // Refused: the sidebar goes back to the page that stays.
        if (_current is { } current) await _dispatcher.ExecuteOnUIThread(() => _window?.Sidebar.Select(SettingsPageCatalog.RootPage(current.Page)));
    }

    private async Task ConfirmCloseAsync(IConfirmBackNavigation confirm)
    {
        if (!await confirm.CanNavigateBackAsync()) return;
        await _dispatcher.ExecuteOnUIThread(() =>
        {
            _closeConfirmed = true;
            try { _window?.Window?.PerformClose(null); }
            finally { _closeConfirmed = false; }
        });
    }

    public async Task CloseAsync()
    {
        if (_stopping) return;
        await _dispatcher.ExecuteOnUIThread(() =>
        {
            _isVisible = false;
            _isActive = false;
            _window?.Close();
        });
        // Closing raises Closing, which clears too; clearing here makes the reset complete before returning.
        await ClearAsync();
    }

    public async Task StopAsync()
    {
        if (_stopping) return;
        _stopping = true;
        WeakReferenceMessenger.Default.UnregisterAll(this);
        await _gate.WaitAsync();
        try
        {
            await ReleaseAsync(_currentController);
            _currentController = null;
            _current = null;
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                _window?.ClearPage();
                _window?.Close();
            });
        }
        finally { _gate.Release(); }
    }

    /// <summary>A page asked for another Settings root, such as the Wino Intelligence page's Voice Control button.</summary>
    public void Receive(SettingsRootNavigationRequested message)
    {
        if (_stopping || _window is null) return;
        _ = ObserveAsync(ShowAsync(message.PageType));
    }

    public void Receive(LanguageChanged message)
    {
        if (_stopping || _window is null) return;
        _ = ObserveAsync(ReloadAsync());
    }

    /// <summary>
    /// Mirrors SettingsMenuProvider: rebuild the sidebar when the entitlement changes, and leave the
    /// Wino Intelligence sub-pages for the Wino Intelligence page when access is lost (Windows SettingsPage).
    /// </summary>
    public void Receive(WinoIntelligenceEntitlementChanged message)
    {
        if (_stopping || _window is null) return;
        // Every snapshot refresh republishes the entitlement. Only an access change affects the
        // sidebar; recreating the current page here restarted the Intelligence page's own refresh,
        // which published again and reloaded the page in an endless loop.
        bool canAccess = message.Entitlement.CanAccessSurfaces;
        if (_lastCanAccessIntelligence == canAccess) return;
        _lastCanAccessIntelligence = canAccess;
        _ = ObserveAsync(ReloadForEntitlementAsync(canAccess));
    }

    private async Task ReloadForEntitlementAsync(bool canAccess)
    {
        await _dispatcher.ExecuteOnUIThread(() => _window?.Sidebar.Reload());
        if (!canAccess && _current is { } current && IsIntelligenceSubPage(current.Page))
            await NavigateAsync(new Entry(WinoPage.WinoIntelligencePage, null), NavigationMode.New);
    }

    private static bool IsIntelligenceSubPage(WinoPage page)
        => page is WinoPage.WinoIntelligenceManagementPage or WinoPage.IntelligenceCoveragePage or WinoPage.MailClassificationPage;

    private bool CanAccessIntelligence()
    {
#if DEBUG
        if (DebugIntelligenceAccess) return true;
#endif
        return _services.GetService<IWinoAccountIntelligenceSnapshotService>()?.CurrentEntitlement?.CanAccessSurfaces ?? false;
    }

#if DEBUG
    /// <summary>Debug bridge <c>intelaccess on</c>: opens the Intelligence sub-pages without a subscription, for checks with demo data.</summary>
    internal static bool DebugIntelligenceAccess { get; set; }
#endif

    private async Task ReloadAsync()
    {
        await _dispatcher.ExecuteOnUIThread(() => _window?.Sidebar.Reload());
        if (_current is not null) await NavigateAsync(_current, NavigationMode.Refresh);
    }

    private SettingsWindowController EnsureWindow()
    {
        if (_window is not null) return _window;
        var window = new SettingsWindowController(_services.GetRequiredService<ISettingsCatalog>());
        window.BackRequested += (_, _) => _ = ObserveAsync(GoBackAsync());
        window.ForwardRequested += (_, _) => _ = ObserveAsync(GoForwardAsync());
        window.SidebarPageSelected += (_, page) =>
        {
            if (_current?.Page == page) return;
            _ = ObserveAsync(LeaveToSidebarPageAsync(page));
        };
        // A page with unsaved work (the theme editor) is asked before the window closes, then closed.
        window.ShouldClose = () =>
        {
            if (_closeConfirmed || CurrentConfirmation() is not { } confirm) return true;
            _ = ObserveAsync(ConfirmCloseAsync(confirm));
            return false;
        };
        window.ActiveChanged += (_, active) => _isActive = active;
        window.Closing += (_, _) =>
        {
            _isVisible = false;
            _isActive = false;
            _ = ObserveAsync(ClearAsync());
        };
        _window = window;
        return window;
    }

    /// <summary>Closing the window releases its page and history; reopening starts at the default page.</summary>
    private async Task ClearAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var previous = _currentController;
            _currentController = null;
            _current = null;
            _back.Clear();
            _forward.Clear();
            _backCount = 0;
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                _window?.ClearPage();
                _window?.SetNavigationState(false, false);
            });
            await ReleaseAsync(previous);
        }
        finally { _gate.Release(); }
    }

    /// <param name="requested">The page for <see cref="NavigationMode.New"/> and <see cref="NavigationMode.Refresh"/>; history supplies it otherwise.</param>
    private async Task NavigateAsync(Entry? requested, NavigationMode mode)
    {
        if (_stopping) return;
        IWinoViewController? activate = null;
        Entry? target;
        await _gate.WaitAsync();
        try
        {
            if (_stopping || _window is null) return;
            target = mode switch
            {
                NavigationMode.Back => _back.Count > 0 ? _back[^1] : null,
                NavigationMode.Forward => _forward.Count > 0 ? _forward[^1] : null,
                _ => requested
            };
            if (target is null) return;
            // The Wino Intelligence page is always listed and explains the subscription; only its sub-pages need access.
            if (mode == NavigationMode.New && IsIntelligenceSubPage(target.Page) && !CanAccessIntelligence())
                target = new Entry(WinoPage.WinoIntelligencePage, null);

            NSViewController controller = null!;
            string title = string.Empty;
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                controller = CreateController(target.Page);
                title = ResolveTitle(controller, target.Page);
                _ = controller.View;
            });

            switch (mode)
            {
                case NavigationMode.Back:
                    _back.RemoveAt(_back.Count - 1);
                    if (_current is not null) _forward.Add(_current);
                    break;
                case NavigationMode.Forward:
                    _forward.RemoveAt(_forward.Count - 1);
                    if (_current is not null) _back.Add(_current);
                    break;
                case NavigationMode.Refresh:
                    break;
                default:
                    if (_current is not null) _back.Add(_current);
                    _forward.Clear();
                    break;
            }
            _backCount = _back.Count;

            var previous = _currentController;
            _current = target;
            _currentController = controller;
            await _dispatcher.ExecuteOnUIThread(() =>
            {
                Detach(previous);
                _window.SetPage(controller, title, target.Page, SettingsPageCatalog.RootPage(target.Page), ResolveDescription(controller));
                Attach(controller);
                _window.SetNavigationState(_back.Count > 0, _forward.Count > 0);
            });
            _ = ObserveAsync(ReleaseAsync(previous));
            activate = controller as IWinoViewController;
        }
        finally { _gate.Release(); }

        if (activate is not null)
        {
            try { await activate.ActivateAsync(mode == NavigationMode.Refresh ? NavigationMode.Refresh : mode, target.Parameter); }
            catch (ObjectDisposedException) { }
            catch (Exception exception) { _logger.CaptureException(exception, nameof(SettingsWindowPresenter)); }
        }
    }

    private NSViewController CreateController(WinoPage page)
    {
        if (!_registry.TryGet(page, out var type, out var host) || host != MacPageHost.SettingsWindow || type == typeof(SettingsPlaceholderViewController))
            return new SettingsPlaceholderViewController(page);
        try
        {
            return (NSViewController)Infrastructure.PageScopes.Resolve(_services, type);
        }
        catch (Exception exception)
        {
            _logger.CaptureException(exception, nameof(SettingsWindowPresenter));
            return new SettingsPlaceholderViewController(page, SettingsPlaceholderViewController.FailedMessage);
        }
    }

    private static string ResolveTitle(NSViewController controller, WinoPage page)
        => controller is ISettingsPageTitleSource { PageTitle: { Length: > 0 } title } ? title : SettingsPageCatalog.Title(page);

    private static string? ResolveDescription(NSViewController controller)
        => (controller as ISettingsPageTitleSource)?.PageDescription;

    private void Attach(NSViewController controller)
    {
        if (controller is ISettingsPageTitleSource source) source.PageTitleChanged += PageTitleChanged;
    }

    private void Detach(NSViewController? controller)
    {
        if (controller is ISettingsPageTitleSource source) source.PageTitleChanged -= PageTitleChanged;
    }

    private void PageTitleChanged(object? sender, EventArgs args)
    {
        if (sender is not NSViewController controller || !ReferenceEquals(controller, _currentController) || _current is null) return;
        var page = _current.Page;
        _ = _dispatcher.ExecuteOnUIThread(() => _window?.SetTitle(ResolveTitle(controller, page), page, SettingsPageCatalog.RootPage(page), ResolveDescription(controller)));
    }

    private async Task ReleaseAsync(NSViewController? controller)
    {
        if (controller is null) return;
        await _dispatcher.ExecuteOnUIThread(() => Detach(controller));
        try
        {
            if (controller is IWinoViewController page) await page.ReleaseAsync();
        }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(SettingsWindowPresenter)); }
        finally { await _dispatcher.ExecuteOnUIThread(controller.Dispose); }
    }

    private async Task ObserveAsync(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(SettingsWindowPresenter)); }
    }
}
