using System.ComponentModel;
using AppKit;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.Controls.Core.AccountIcon;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Extras;
using Wino.Mail.MacOS.Views.Shell;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell;
using Wino.Mail.ViewModels.Shell.Contracts;

namespace Wino.Mail.MacOS.Views;

/// <summary>
/// The main window's content: the theme backdrop under everything, a split with the Wino shell
/// pane and the mode content, and the unified toolbar that replaces the Windows title bar
/// (docs/macos-design-decisions.md, Revision 2). Modes activate like the Windows WinoAppShell:
/// the provider publishes its menu and navigates its root page into the content host. The shell
/// never inspects its content page beyond <see cref="IShellCommandTarget"/> and <see cref="IShellSearchTarget"/>.
/// </summary>
public sealed partial class WinoAppShellViewController : WinoViewController<WinoAppShellViewModel>
{
    private const double BriefingPanelWidth = 400;
    private const double SidebarMinimumWidth = 220;
    private const double SidebarReopenMargin = 8;
    private const float SidebarMinimumPriority = 999;
    private const float SidebarMinimumLiveResizePriority = 490;
    private const double SidebarDefaultWidth = 280;
    private const string SidebarWidthKey = "WinoShellSidebarWidth";
    // Above the split items' holding priorities and the content pages' own width preferences, below a divider
    // drag (490) and the live-resize minimum, so the pane keeps the user's width whichever page is shown.
    private const float SidebarWidthPriority = 480;

    private readonly INavigationService _navigation;
    private readonly IStatePersistanceService _state;
    private readonly IServiceProvider _services;
    private readonly NSSplitViewController _split = new();
    private readonly NSViewController _contentHost = new();
    private readonly NSView _content = new() { TranslatesAutoresizingMaskIntoConstraints = false };
    private readonly WinoZoneView _emptyZone = new();
    private ShellSidebarViewController? _sidebar;
    private NSSplitViewItem? _sidebarItem;
    private Foundation.NSObject? _splitResizeObserver;
    private NSLayoutConstraint? _sidebarMinimum;
    private NSLayoutConstraint? _sidebarWidth;
    private nfloat _autoCollapsedWidth;
    private ShellToolbar? _toolbar;
    private NSViewController? _child;
    private IShellCommandTarget? _commandTarget;
    private IShellMenuProvider? _provider;
    private INotifyPropertyChanged? _titleSource;
    private readonly ShellModeActivator _modes;
    private IDailyBriefingPresenter? _briefing;
    private NSViewController? _briefingPanel;
    private bool _briefingOpen;
    private AgendaPaneViewModel? _agenda;
    private AgendaPanelViewController? _agendaPanel;
    private bool _agendaOpen;
    private Foundation.NSObject? _outsideClickMonitor;

    public WinoAppShellViewController(WinoAppShellViewModel viewModel, INavigationService navigation, IStatePersistanceService state,
        IServiceProvider services, IDispatcher dispatcher, IWinoLogger logger) : base(viewModel, dispatcher, logger)
    {
        _navigation = navigation;
        _state = state;
        _services = services;
        _modes = new ShellModeActivator(viewModel, state, ReportError);
    }

    public IShellCommandTarget? CommandTarget => _commandTarget;
    public IShellSearchTarget? SearchTarget => _child as IShellSearchTarget;

    /// <summary>The mode currently on screen.</summary>
    public WinoApplicationMode? ActiveMode => _modes.ActiveMode;

    /// <summary>The mail shell client, available in every mode (sidebar context menus use it).</summary>
    internal IMailShellClient? MailClient => _services.GetService<IMailShellClient>();

    /// <summary>The application router.</summary>
    internal AppKitNavigationService Navigation => _services.GetRequiredService<AppKitNavigationService>();

    public override void LoadView()
    {
        var pictures = _services.GetService<IPictureStorageService>();
        var context = new ShellPaneContext(
            account => pictures is null
                ? MailAccountIconInfoFactory.CreateProviderFallback(account.ProviderType, account.SpecialImapProvider)
                : MailAccountIconInfoFactory.Create(account, pictures),
            () => ViewModel.PreferencesService.FirstDayOfWeek,
            () => ViewModel.PreferencesService.IsCompactAccountMenuItemEnabled);
        var menus = new ShellSidebarMenuContext(MailClient, Navigation, Dispatcher, ReportError, FixAccountAsync);
        _sidebar = new ShellSidebarViewController(Dispatcher, ReportError, Select, SwitchMode, FixAccount, context, menus)
        {
            KeyboardChoice = FocusListAfterKeyboardChoice
        };
        _sidebarItem = NSSplitViewItem.FromViewController(_sidebar);
        _sidebarItem.MaximumThickness = 380;
        _sidebarItem.CanCollapse = true;
        // The shell collapses the pane on a narrow window itself (SplitViewResized): AppKit's own
        // collapse re-expands the pane while the window is still too narrow, and the two loop.
        _sidebarItem.CanCollapseFromWindowResize = false;
        _sidebarItem.HoldingPriority = 262;
        // The split view treats a minimum stronger than the window size as fixed: opening the pane
        // widens a narrow window. During a live resize the minimum turns soft so a narrowing drag
        // squeezes the pane, which is the cue to collapse it.
        _sidebarMinimum = _sidebar.View.WidthAnchor.ConstraintGreaterThanOrEqualTo((nfloat)SidebarMinimumWidth);
        _sidebarMinimum.Priority = SidebarMinimumPriority;
        _sidebarMinimum.Active = true;
        // The Windows pane opens at 280. The width the user drags to is held for every page; without it each
        // page's own layout preferences moved the divider when the mode or page changed.
        _sidebarWidth = _sidebar.View.WidthAnchor.ConstraintEqualTo((nfloat)SavedSidebarWidth());
        _sidebarWidth.Priority = SidebarWidthPriority;
        _sidebarWidth.Active = true;

        // Pages start below the toolbar; while no page is shown an empty zone keeps the layout.
        _contentHost.View = _content;
        _emptyZone.AttachTo(_content, 2, 0, 7, 7, _content.SafeAreaLayoutGuide.TopAnchor);
        var contentItem = NSSplitViewItem.FromViewController(_contentHost);
        contentItem.MinimumThickness = 560;

        // Windows draws no line between the pane and the content: a thin, transparent divider.
        _split.SplitView = new ClearDividerSplitView();
        _split.SplitView.IsVertical = true;
        _split.SplitView.DividerStyle = NSSplitViewDividerStyle.Thin;
        _split.SplitView.AutosaveName = "WinoShellSplit.v3";
        _split.AddSplitViewItem(_sidebarItem);
        _split.AddSplitViewItem(contentItem);
        _splitResizeObserver = Foundation.NSNotificationCenter.DefaultCenter.AddObserver(
            new Foundation.NSString("NSSplitViewDidResizeSubviewsNotification"), _ => SplitViewResized(), _split.SplitView);

        // The theme backdrop fills the whole window: title bar, pane and content sit on it.
        var root = new LiveResizeView(live =>
        {
            if (_sidebarMinimum is not null) _sidebarMinimum.Priority = live ? SidebarMinimumLiveResizePriority : SidebarMinimumPriority;
            if (!live && _sidebarWidth is not null && _sidebarItem is { Collapsed: false }) _sidebarWidth.Active = true;
        });
        WinoLayout.Fill(new ThemeBackdropView(), root);
        AddChildViewController(_split);
        Layout.Fill(_split.View, root);
        View = root;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() => SetSidebarCollapsed(!ViewModel.PreferencesService.IsNavigationPaneOpened));

        _toolbar = new ShellToolbar(() => SearchTarget, ToggleSidebar, Synchronize, ToggleBriefing, ShowWhatsNew, OpenAccount, ReportError,
            () => _commandTarget is { ShowsMailActions: true }, CanExecuteCommand, IsCommandActive, (command, anchor) => { if (_commandTarget is { } target && target.CanExecute(command)) target.Execute(command, anchor); });
        _toolbar.SidebarSplitView = _split.SplitView;
        _toolbar.ModeSelected = SwitchMode;
        _toolbar.AgendaToggled = _ => ToggleAgenda();
        _toolbar.SetAccountHidden(ViewModel.PreferencesService.IsWinoAccountButtonHidden);
        _toolbar.SetCommandLayout(ReaderCommandLayout.Parse(ViewModel.PreferencesService.ReaderCommandLayout));
        _toolbar.SetCommandLabels(ViewModel.PreferencesService.IsShowActionLabelsEnabled);
        _sidebar.SetModeSwitcherStyle(ViewModel.PreferencesService.ModeSwitcherStyle);
        ViewModel.PreferencesService.PreferenceChanged += PreferenceChanged;
        Bindings.Own(new PropertyBinding<WinoAppShellViewModel, bool>(ViewModel, nameof(ViewModel.IsRelayFallbackActive),
            vm => vm.IsRelayFallbackActive, active => _toolbar?.SetRelayFallbackActive(active), Dispatcher, ReportError));

        Bindings.Own(new PropertyBinding<WinoAppShellViewModel, ShellMenu?>(ViewModel, nameof(ViewModel.CurrentMenu),
            vm => vm.CurrentMenu, menu => _sidebar.Bind(menu), Dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<WinoAppShellViewModel, object?>(ViewModel, nameof(ViewModel.SelectedMenuItem),
            vm => vm.SelectedMenuItem, item => { _sidebar.SetSelectedItem(item as IMenuItem); ObserveTitle(item as INotifyPropertyChanged); UpdateTitle(); }, Dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<WinoAppShellViewModel, IShellMenuProvider?>(ViewModel, nameof(ViewModel.CurrentProvider),
            vm => vm.CurrentProvider, ObserveProvider, Dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<WinoAppShellViewModel, WinoApplicationMode>(ViewModel, nameof(ViewModel.CurrentMode),
            vm => vm.CurrentMode, mode => { _sidebar.SetMode(mode); UpdateTitle(); UpdateToolbarModes(); CloseSidePanes(); }, Dispatcher, ReportError));
        Bindings.Own(new PropertyBinding<WinoAppShellViewModel, AppModeVisibility?>(ViewModel, nameof(ViewModel.ModeVisibility),
            vm => vm.ModeVisibility, visibility => { _sidebar.SetModeVisibility(visibility); UpdateToolbarModes(); }, Dispatcher, ReportError));
#if DEBUG
        // "folder NAME" invokes the first folder menu item with that name, as a sidebar click would.
        // "account TEXT" invokes the account menu item whose account name or address contains TEXT.
        Infrastructure.MacDebugBridge.Register("toolbar-commands", _ => Task.FromResult(_toolbar?.DumpCommands() ?? "no toolbar"));
        // "sidepanes" prints the Daily briefing and Agenda state, "sidepanes toggle briefing|agenda" clicks a segment of the
        // toolbar group and "sidepanes click X Y" posts a mouse click at a point of the window (top-left origin).
        Infrastructure.MacDebugBridge.Register("sidepanes", args =>
        {
            if (args.Length >= 2 && args[0] == "toggle") _toolbar?.DebugToggleSidePane(args[1] == "agenda");
            if (args.Length >= 3 && args[0] == "click" && View.Window is { ContentView: { } content } window
                && double.TryParse(args[1], System.Globalization.CultureInfo.InvariantCulture, out var x)
                && double.TryParse(args[2], System.Globalization.CultureInfo.InvariantCulture, out var y))
            {
                var point = new CoreGraphics.CGPoint(x, content.Frame.Height - y);
                foreach (var type in new[] { NSEventType.LeftMouseDown, NSEventType.LeftMouseUp })
                    NSApplication.SharedApplication.PostEvent(NSEvent.MouseEvent(type, point, 0, Foundation.NSProcessInfo.ProcessInfo.SystemUptime,
                        window.WindowNumber, null, 0, 1, 1), false);
            }
            var surface = (_briefingOpen ? _briefingPanel?.View : _agendaOpen ? _agendaPanel?.View : null)?.Subviews.OfType<Extras.SidePanelSurfaceView>().FirstOrDefault();
            return Task.FromResult($"briefing={_briefingOpen} agenda={_agendaOpen} monitor={_outsideClickMonitor is not null} material={surface?.UsesMaterial} "
                + $"focus={View.Window?.FirstResponder?.GetType().Name} {_toolbar?.DumpSidePanes()}");
        });
        Infrastructure.MacDebugBridge.Register("newmail", _ =>
        {
            var item = ViewModel.CurrentMenu?.Items.OfType<NewMailMenuItem>().FirstOrDefault();
            if (item is null) return Task.FromResult("not found");
            Select(item);
            return Task.FromResult("ok");
        });
        Infrastructure.MacDebugBridge.Register("account-select", args =>
        {
            var text = string.Join(' ', args);
            var match = ViewModel.CurrentMenu?.Items
                .SelectMany(item => item is AccountGroupMenuItem group ? group.SubMenuItems.ToArray() : new[] { item })
                .OfType<IAccountMenuItem>().FirstOrDefault(item => item.HoldingAccounts.Any(account =>
                (account.Name?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)
                || (account.Address?.Contains(text, StringComparison.OrdinalIgnoreCase) ?? false)));
            if (match is null) return Task.FromResult("not found");
            Select(match);
            return Task.FromResult("ok");
        });
        // "menu-items" lists the current pane menu's top-level items with their types and child counts.
        Infrastructure.MacDebugBridge.Register("menu-items", _ =>
        {
            var items = ViewModel.CurrentMenu?.Items;
            if (items is null)
            {
                string mail;
                try { mail = _services.GetService<Wino.Mail.ViewModels.MailAppShellViewModel>() is { } shell ? $"mail shell menu={shell.ShellMenu is not null}" : "mail shell not registered"; }
                catch (Exception exception) { mail = "mail shell failed: " + exception; }
                return Task.FromResult($"no menu; provider={ViewModel.CurrentProvider?.GetType().Name}; {mail}");
            }
            return Task.FromResult($"{items.Count}: " + string.Join(" | ", items.Select(item =>
                $"{item.GetType().Name}{(item is Wino.Mail.ViewModels.MenuItems.AccountMenuItem account ? $" tree={account.IsTreeNode} expanded={account.IsExpanded} children={account.TreeItems.Count}" : string.Empty)}")));
        });
        Infrastructure.MacDebugBridge.Register("folder", args =>
        {
            // "folder ACCOUNT:NAME" limits the match to the account whose name or address contains ACCOUNT.
            var name = string.Join(' ', args);
            string? accountFilter = null;
            if (name.IndexOf(':') is var colon and > 0) { accountFilter = name[..colon]; name = name[(colon + 1)..]; }
            static IEnumerable<IMenuItem> Walk(IEnumerable<IMenuItem> items) => items.SelectMany(item =>
                new[] { item }.Concat(Walk(ShellMenuItemRules.Children(item))));
            var match = ViewModel.CurrentMenu is { } menu
                ? Walk(menu.Items).OfType<IBaseFolderMenuItem>().FirstOrDefault(f => string.Equals(f.FolderName, name, StringComparison.OrdinalIgnoreCase)
                    && (accountFilter is null || f is IFolderMenuItem { ParentAccount: { } account }
                        && ((account.Name?.Contains(accountFilter, StringComparison.OrdinalIgnoreCase) ?? false)
                            || (account.Address?.Contains(accountFilter, StringComparison.OrdinalIgnoreCase) ?? false))))
                : null;
            if (match is null) return Task.FromResult("not found");
            Select(match);
            return Task.FromResult("ok");
        });
#endif
        _state.PropertyChanged += StateChanged;
        WeakReferenceMessenger.Default.Register<WinoAppShellViewController, DailyBriefingOpenRequested>(this, static (shell, _) => shell.OpenBriefingRequested());
        // Rows keep the text they were configured with (New Mail, New Event), and the title is composed here,
        // so both are rebuilt in the new language; the ViewModel rebuilds the account and folder items itself.
        WeakReferenceMessenger.Default.Register<WinoAppShellViewController, LanguageChanged>(this, static (shell, _) =>
            NSApplication.SharedApplication.BeginInvokeOnMainThread(shell.ApplyLanguage));
        Bindings.Own(new ActionDisposable(() =>
        {
            WeakReferenceMessenger.Default.Unregister<DailyBriefingOpenRequested>(this);
            WeakReferenceMessenger.Default.Unregister<LanguageChanged>(this);
            _state.PropertyChanged -= StateChanged;
            ObserveProvider(null);
            ObserveTitle(null);
            ObserveBriefing(null);
            ReleaseAgenda();
            StopFollowingOutsideClicks();
            DetachAccessibility();
        }));
        ObserveBriefing(_services.GetService<IDailyBriefingPresenter>());
        ObserveAgenda();
        _ = RefreshWhatsNewAsync();
    }

    /// <summary>Called by the shell window once it exists, to install the toolbar.</summary>
    public void AttachToWindow(NSWindow window)
    {
        _ = View;
        window.Toolbar = _toolbar!.CreateToolbar();
        window.ToolbarStyle = NSWindowToolbarStyle.Unified;
        // The toolbar draws the title over the content (ShellToolbar title item); the window keeps it for the Window menu.
        window.TitleVisibility = NSWindowTitleVisibility.Hidden;
        UpdateTitle();
        _toolbar.Revalidate();
        AttachAccessibility(window);
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        ViewModel.OnNavigatedTo(mode, parameter!);
        var start = ShellModeActivator.StartMode(_state, candidate => _navigation is not AppKitNavigationService router || router.IsModeAvailable(candidate),
            ViewModel.PreferencesService.HiddenApplicationModes);
        await ActivateModeAsync(start, new ShellModeActivationContext { IsInitialActivation = true });
#if DEBUG
        Settings.DeviceAiDebug.Register(() => _services.GetRequiredService<IDeviceAiService>(), ShowDeviceAiTipIfNeeded, PressDeviceAiTip, DescribeDeviceAiTip);
#endif
        ShowDeviceAiTipIfNeeded();
    }

    /// <summary>
    /// Switches the shell to a mode the way the Windows WinoAppShell.ActivateMode does (shared
    /// <see cref="ShellModeActivator"/>). A mode whose page is not built yet leaves the content empty rather than failing.
    /// </summary>
    public async Task ActivateModeAsync(WinoApplicationMode mode, ShellModeActivationContext? context)
    {
        if (Accessibility.StartInMainList && mode != WinoApplicationMode.Settings) RequestListFocusAfterNavigation(announceEmpty: false);
        if (await _modes.ActivateAsync(mode, context, ClearContentAsync, Dispatcher, () => _child is not null, ModeTitle))
            await Dispatcher.ExecuteOnUIThread(() => { UpdateTitle(); UpdateToolbarModes(); ApplyAgenda(); });
    }

    private static string ModeTitle(WinoApplicationMode mode) => mode switch
    {
        WinoApplicationMode.Calendar => "Wino " + Translator.KeyboardShortcuts_ModeCalendar,
        WinoApplicationMode.Contacts => "Wino " + Translator.ContactsPage_Title,
        WinoApplicationMode.Tasks => "Wino " + Translator.ToDoPage_Title,
        _ => "Wino Mail"
    };

    public async Task SetContentAsync(NSViewController controller, object? parameter)
    {
        if (_child is IWinoViewController previous) await previous.ReleaseAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            DetachCommandTarget();
            _toolbar?.DetachSearchTarget();
            _child?.View.RemoveFromSuperview();
            _child?.RemoveFromParentViewController();
            _child?.Dispose();
            _child = controller;
            _emptyZone.Hidden = true;
            _contentHost.AddChildViewController(controller);
            PinBelowToolbar(controller.View);
            if (_briefingPanel is { } panel) _content.AddSubview(panel.View, NSWindowOrderingMode.Above, controller.View);
            if (_agendaPanel is { } agenda) _content.AddSubview(agenda.View, NSWindowOrderingMode.Above, controller.View);
            AttachCommandTarget(controller as IShellCommandTarget);
            _toolbar?.ResetSearch();
        });
        if (controller is IWinoViewController next) await next.ActivateAsync(NavigationMode.New, parameter);
        await Dispatcher.ExecuteOnUIThread(() => { if (_child == controller) FocusPendingListAfterNavigation(controller); });
    }

    public async Task ClearContentAsync()
    {
        if (_child is IWinoViewController previous) await previous.ReleaseAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            DetachCommandTarget();
            _toolbar?.DetachSearchTarget();
            _child?.View.RemoveFromSuperview();
            _child?.RemoveFromParentViewController();
            _child?.Dispose();
            _child = null;
            _emptyZone.Hidden = false;
        });
    }

    public override async Task ReleaseAsync()
    {
        if (_child is IWinoViewController child) await child.ReleaseAsync();
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            ViewModel.PreferencesService.PreferenceChanged -= PreferenceChanged;
            DetachCommandTarget();
            _child?.Dispose();
            _child = null;
            ViewModel.ShutdownProviders();
        });
        await base.ReleaseAsync();
    }

    /// <summary>
    /// The window uses a full-size content view so the pane runs under the toolbar; content
    /// pages start below it, at the content area's safe-area top, while the backdrop fills behind.
    /// The empty zone keeps the Windows inner-frame gutters (0, 0, 7, 7).
    /// </summary>
    private void PinBelowToolbar(NSView view)
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        _content.AddSubview(view);
        NSLayoutConstraint.ActivateConstraints(
        [
            view.TopAnchor.ConstraintEqualTo(_content.SafeAreaLayoutGuide.TopAnchor),
            view.LeadingAnchor.ConstraintEqualTo(_content.LeadingAnchor),
            view.TrailingAnchor.ConstraintEqualTo(_content.TrailingAnchor),
            view.BottomAnchor.ConstraintEqualTo(_content.BottomAnchor)
        ]);
    }

    /// <summary>Menu-bar entry point for mail actions.</summary>
    public void ExecuteCommand(ShellCommand command)
    {
        if (_commandTarget is { } target && target.CanExecute(command)) target.Execute(command, null);
    }

    public bool CanExecuteCommand(ShellCommand command) => _commandTarget?.CanExecute(command) == true;

    public bool IsCommandActive(ShellCommand command) => _commandTarget?.IsCommandActive(command) == true;

    /// <summary>The content page's ViewModel, for keyboard shortcut eligibility (Windows rootPage.AssociatedViewModel).</summary>
    public object? ContentViewModel => (_child as IViewModelHost)?.AssociatedViewModel;

    /// <summary>
    /// Windows KeyboardShortcutController.DispatchAsync for the root page: the content page's ViewModel
    /// handles the shortcut first, then the mode's provider (WinoAppShellViewModel.KeyboardShortcutHookForMode).
    /// </summary>
    public async Task RouteKeyboardShortcutAsync(Wino.Core.Domain.Models.KeyboardShortcutTriggerDetails details)
    {
        if (ContentViewModel is Wino.Mail.ViewModels.Common.CoreBaseViewModel page) await page.KeyboardShortcutHook(details);
        if (!details.Handled) await ViewModel.KeyboardShortcutHookForMode(details);
    }

    public void ToggleSidebar()
    {
        if (_sidebarItem is null) return;
        _autoCollapsedWidth = 0;
        bool collapse = !_sidebarItem.Collapsed;
        if (collapse) PrepareSidebarCollapse();
        ((NSSplitViewItem)_sidebarItem.Animator).Collapsed = collapse;
        ViewModel.PreferencesService.IsNavigationPaneOpened = !collapse;
    }

    private void PreferenceChanged(object? sender, string name)
    {
        if (name == nameof(IPreferencesService.IsWinoAccountButtonHidden))
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _toolbar?.SetAccountHidden(ViewModel.PreferencesService.IsWinoAccountButtonHidden));
        // The folder navigation style rebuilds the menu, which re-measures its new rows; a reload here would race that rebuild.
        else if (name == nameof(IPreferencesService.IsCompactAccountMenuItemEnabled))
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _sidebar?.ReloadRows());
        else if (name == nameof(IPreferencesService.ReaderCommandLayout))
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
                _toolbar?.SetCommandLayout(ReaderCommandLayout.Parse(ViewModel.PreferencesService.ReaderCommandLayout)));
        else if (name == nameof(IPreferencesService.IsShowActionLabelsEnabled))
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _toolbar?.SetCommandLabels(ViewModel.PreferencesService.IsShowActionLabelsEnabled));
        else if (name == nameof(IPreferencesService.ModeSwitcherStyle))
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => _sidebar?.SetModeSwitcherStyle(ViewModel.PreferencesService.ModeSwitcherStyle));
    }

    /// <summary>
    /// Collapses the pane when a window drag squeezes it below its minimum (the content page is
    /// already at its own minimum then) and expands it again once the drag passes that width.
    /// A pane closed with the toggle stays closed.
    /// </summary>
    private void SplitViewResized()
    {
        if (_sidebarItem is null || _sidebar is null) return;
        UpdateToolbarModes();
        // The split view draws the divider in its own layer; after an animated collapse the old line stayed visible
        // under the content's transparent header rows.
        _split.SplitView.NeedsDisplay = true;
        if (_sidebarWidth is not null)
        {
            if (_sidebarItem.Collapsed) _sidebarWidth.Active = false;
            else if (!_sidebarWidth.Active && _content.Window is not { InLiveResize: true }) _sidebarWidth.Active = true;
            // A page that cannot fit moves the divider too; only the user's own drag changes the width kept for every page.
            else if (_split.SplitView is ClearDividerSplitView { IsTrackingDivider: true } && _sidebar.View.Frame.Width >= SidebarMinimumWidth)
                RememberSidebarWidth(_sidebar.View.Frame.Width);
        }
        if (_content.Window is not { InLiveResize: true } window) return;
        if (!_sidebarItem.Collapsed)
        {
            var squeeze = (nfloat)SidebarMinimumWidth - _sidebar.View.Frame.Width;
            if (squeeze < 1) return;
            _autoCollapsedWidth = window.Frame.Width + squeeze;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => SetSidebarCollapsed(true));
        }
        else if (_autoCollapsedWidth > 0 && window.Frame.Width >= _autoCollapsedWidth + SidebarReopenMargin)
        {
            _autoCollapsedWidth = 0;
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => SetSidebarCollapsed(false));
        }
    }

    private void SetSidebarCollapsed(bool collapsed)
    {
        if (_sidebarItem is not { } item || item.Collapsed == collapsed) return;
        if (collapsed) PrepareSidebarCollapse();
        item.Collapsed = collapsed;
    }

    private void PrepareSidebarCollapse()
    {
        if (_sidebarWidth is not null) _sidebarWidth.Active = false;
        // Without this the window hands the pane's focus to the next key view, the search field, which then shows its focus ring.
        if (_sidebar?.View is { } pane && pane.Window?.FirstResponder is NSView focused && focused.IsDescendantOf(pane))
            pane.Window.MakeFirstResponder(null);
    }

    /// <summary>A collapsed pane takes its mode switcher with it; the toolbar then offers the modes as a menu.</summary>
    private void UpdateToolbarModes()
    {
        if (_toolbar is null || _sidebarItem is null) return;
        _toolbar.SetModes(ViewModel.CurrentMode, ViewModel.ModeVisibility?.VisibleModes, _sidebarItem.Collapsed);
    }

    private static double SavedSidebarWidth()
    {
        var defaults = Foundation.NSUserDefaults.StandardUserDefaults;
        var saved = defaults.DoubleForKey(SidebarWidthKey);
        if (saved >= SidebarMinimumWidth) return saved;
        // Before the width had its own key, the split view's autosaved frames held it ("x, y, width, height, collapsed, hidden").
        if (defaults["NSSplitView Subview Frames WinoShellSplit.v3"] is Foundation.NSArray { Count: > 0 } frames
            && frames.GetItem<Foundation.NSString>(0)?.ToString().Split(',') is { Length: > 2 } parts
            && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width)
            && width >= SidebarMinimumWidth)
            return width;
        return SidebarDefaultWidth;
    }

    private void RememberSidebarWidth(nfloat width)
    {
        if (_sidebarWidth is null || Math.Abs(_sidebarWidth.Constant - width) < 0.5) return;
        _sidebarWidth.Constant = width;
        Foundation.NSUserDefaults.StandardUserDefaults.SetDouble(width, SidebarWidthKey);
    }

    public void FocusSearch() => _toolbar?.FocusSearch();

    /// <summary>Sets the toolbar search text without notifying the search target.</summary>
    public void SetSearchText(string text) => _toolbar?.SetSearchText(text);

    /// <summary>Shows a query the page ran on its own, unless the user is editing the field.</summary>
    public void ShowSearchText(string text) => _toolbar?.ShowSearchText(text);

    /// <summary>Raised when the current page's command availability changes, for menu validation.</summary>
    public event EventHandler? CommandStateChanged;

    /// <summary>File › New: the current mode's "new item" pane entry (new mail, event, contact or list).</summary>
    public void NewItem()
    {
        if (_provider is IMailShellClient mail) { Select(mail.CreatePrimaryMenuItem); return; }
        var item = ViewModel.CurrentMenu?.Items.FirstOrDefault(entry => entry is NewMailMenuItem or NewContactMenuItem or NewTaskListMenuItem);
        if (item is not null) Select(item);
    }

    public void OpenSettings() => _navigation.ChangeApplicationMode(WinoApplicationMode.Settings);

    private void SwitchMode(WinoApplicationMode mode)
    {
        if (mode == WinoApplicationMode.Settings)
        {
            OpenSettings();
            if (_modes.ActiveMode is { } current) _sidebar?.SetMode(current);
            return;
        }
        _navigation.ChangeApplicationMode(mode);
    }

    private void OpenAccount(NSView anchor)
    {
        if (_services.GetService<IWinoAccountPresenter>() is { } presenter) { presenter.Show(anchor); return; }
        if (!_navigation.Navigate(WinoPage.WinoAccountManagementPage)) OpenSettings();
    }

    private async void FixAccount(IMenuItem item)
    {
        try { await FixAccountAsync(item); }
        catch (Exception exception) { ReportError(exception); }
    }

    private Task FixAccountAsync(IMenuItem item)
        => _provider is IMailShellClient mail && item is IAccountNavigationMenuItem { Account: { } account }
            ? mail.HandleAccountAttentionAsync(account)
            : ViewModel.InvokeMenuItemAsync(item);

    internal async void Synchronize()
    {
        try { if (_provider is { CanSynchronize: true } provider) await provider.SynchronizeAsync(); }
        catch (Exception exception) { ReportError(exception); }
    }

    private async void Select(IMenuItem item)
    {
        try
        {
            if (!ShellMenuItemRules.IsEnabled(item)) return;
            // Folders select themselves when their navigation starts (MailAppShellViewModel.NavigateFolderAsync).
            // Pre-selecting them here would make that navigation look like a repeat of the current
            // folder and skip it, leaving the previous folder's list on screen. Windows also raises
            // ItemInvoked before the navigation view changes its selection.
            if (ViewModel.HandlesSelection && ShellMenuItemRules.SelectsOnInvoked(item) && item is not IBaseFolderMenuItem)
                ViewModel.SelectedMenuItem = item;
            await ViewModel.InvokeMenuItemAsync(item);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    #region Daily briefing, What's New

    private void ObserveBriefing(IDailyBriefingPresenter? presenter)
    {
        if (_briefing is not null) _briefing.UnseenItemsChanged -= BriefingChanged;
        _briefing = presenter;
        if (presenter is not null) presenter.UnseenItemsChanged += BriefingChanged;
        ApplyBriefing();
    }

    private async void BriefingChanged(object? sender, EventArgs args)
    {
        try { await Dispatcher.ExecuteOnUIThread(ApplyBriefing); }
        catch (Exception exception) { ReportError(exception); }
    }

    private void ApplyBriefing()
    {
        var available = _briefing?.IsAvailable == true;
        // Signing out of the Wino account, or losing Intelligence, takes the open panel away with the button.
        if (!available && _briefingOpen) SetBriefingOpen(false);
        _toolbar?.SetBriefing(available, available && _briefing?.HasUnseenItems == true, _briefingOpen);
    }

    /// <summary>Shows or hides the briefing panel as a right overlay, 400pt wide, under the title bar.</summary>
    private void ToggleBriefing(NSView anchor)
    {
        if (_briefing is null) return;
        if (_briefingPanel is null)
        {
            _briefingPanel = _briefing.CreatePanel(() => SetBriefingOpen(false));
            _contentHost.AddChildViewController(_briefingPanel);
            var panel = _briefingPanel.View;
            panel.TranslatesAutoresizingMaskIntoConstraints = false;
            panel.Hidden = true;
            _content.AddSubview(panel);
            NSLayoutConstraint.ActivateConstraints(
            [
                panel.TopAnchor.ConstraintEqualTo(_content.SafeAreaLayoutGuide.TopAnchor),
                panel.TrailingAnchor.ConstraintEqualTo(_content.TrailingAnchor),
                panel.BottomAnchor.ConstraintEqualTo(_content.BottomAnchor),
                panel.WidthAnchor.ConstraintEqualTo((nfloat)BriefingPanelWidth)
            ]);
        }
        if (!_briefingOpen && _agendaOpen) SetAgendaOpen(false, returnFocus: false);
        SetBriefingOpen(!_briefingOpen);
    }

    /// <summary>Daily briefing settings' Open button, a notification or a quick action: bring the main window forward with the panel open over the current mode.</summary>
    private void OpenBriefingRequested() => _ = Dispatcher.ExecuteOnUIThread(() =>
    {
        if (_briefing is null) return;
        View.Window?.MakeKeyAndOrderFront(null);
        if (!_briefingOpen) ToggleBriefing(View);
    });

    /// <summary>A side panel floats over the page it was opened on; a mode switch replaces that page, so the panel closes.</summary>
    private void CloseSidePanes()
    {
        if (_briefingOpen) SetBriefingOpen(false);
        if (_agendaOpen) SetAgendaOpen(false, returnFocus: false);
    }

    private void SetBriefingOpen(bool open)
    {
        _briefingOpen = open;
        if (_briefingPanel is { } panel)
        {
            if (!open) ReleaseFocusBeforeHiding(panel.View);
            panel.View.Hidden = !open;
        }
        ApplyBriefing();
        FollowOutsideClicks();
    }

    /// <summary>While a side panel is open, a click in the window's content outside it closes the panel and does not reach the page.</summary>
    private void FollowOutsideClicks()
    {
        bool open = _briefingOpen || _agendaOpen;
        if (open && _outsideClickMonitor is null)
            _outsideClickMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(
                NSEventMask.LeftMouseDown | NSEventMask.RightMouseDown | NSEventMask.OtherMouseDown, OutsideClick);
        else if (!open) StopFollowingOutsideClicks();
    }

    private void StopFollowingOutsideClicks()
    {
        if (_outsideClickMonitor is null) return;
        NSEvent.RemoveMonitor(_outsideClickMonitor);
        _outsideClickMonitor = null;
    }

    private NSEvent? OutsideClick(NSEvent theEvent)
    {
        var panel = _briefingOpen ? _briefingPanel?.View : _agendaOpen ? _agendaPanel?.View : null;
        // Toolbar clicks pass, so the panel buttons keep toggling; sheets and popovers are other windows.
        if (panel is null || theEvent.Window is not { } window || !ReferenceEquals(window, View.Window) || window.AttachedSheet is not null)
            return theEvent;
        var location = theEvent.LocationInWindow;
        if (!window.ContentLayoutRect.Contains(location)) return theEvent;
        if (panel.Bounds.Contains(panel.ConvertPointFromView(location, null))) return theEvent;
        if (_briefingOpen) SetBriefingOpen(false);
        if (_agendaOpen) SetAgendaOpen(false, returnFocus: false);
        return null;
    }

    /// <summary>
    /// Hiding a view that holds the key focus hands it to the window's next valid key view, which can be the toolbar
    /// search field; when that empty field loses the focus again it sends its action, which clears the search and
    /// reloads the folder, dropping the mail selection. The side panels therefore give the focus up before they hide.
    /// </summary>
    private static void ReleaseFocusBeforeHiding(NSView panel)
    {
        if (panel.Window is { FirstResponder: NSView focused } window && focused.IsDescendantOf(panel)) window.MakeFirstResponder(null);
    }

    private void ObserveAgenda()
    {
        try { _agenda = _services.GetService<AgendaPaneViewModel>(); }
        catch (Exception exception) { ReportError(exception); }
        if (_agenda is null) return;
        _agenda.AvailabilityChanged += AgendaAvailabilityChanged;
        _agenda.FollowAvailability();
        ApplyAgenda();
    }

    private void AgendaAvailabilityChanged(object? sender, EventArgs args)
        => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => { if (!Bindings.IsDisposed) ApplyAgenda(); });

    /// <summary>As on Windows: the Agenda is offered in every mode while it is available, and turning the setting off closes it.</summary>
    private void ApplyAgenda()
    {
        var offered = _agenda?.IsAvailable == true;
        if (!offered && _agendaOpen) SetAgendaOpen(false, returnFocus: false);
        _toolbar?.SetAgenda(offered, _agendaOpen);
    }

    /// <summary>Shows or hides the Agenda as a right overlay under the title bar, 400pt wide or the content width when narrower.</summary>
    private void ToggleAgenda()
    {
        if (_agenda is null) return;
        if (_agendaPanel is null)
        {
            _agendaPanel = new AgendaPanelViewController(_agenda, Dispatcher, Logger, returnFocus => SetAgendaOpen(false, returnFocus));
            _contentHost.AddChildViewController(_agendaPanel);
            var panel = _agendaPanel.View;
            panel.TranslatesAutoresizingMaskIntoConstraints = false;
            panel.Hidden = true;
            _content.AddSubview(panel);
            var preferred = panel.WidthAnchor.ConstraintEqualTo((nfloat)AgendaPanelViewController.PanelWidth);
            preferred.Priority = 750;
            NSLayoutConstraint.ActivateConstraints(
            [
                panel.TopAnchor.ConstraintEqualTo(_content.SafeAreaLayoutGuide.TopAnchor),
                panel.TrailingAnchor.ConstraintEqualTo(_content.TrailingAnchor),
                panel.BottomAnchor.ConstraintEqualTo(_content.BottomAnchor),
                panel.WidthAnchor.ConstraintLessThanOrEqualTo(_content.WidthAnchor),
                preferred
            ]);
        }
        if (!_agendaOpen && _briefingOpen) SetBriefingOpen(false);
        SetAgendaOpen(!_agendaOpen, returnFocus: false);
    }

    private void SetAgendaOpen(bool open, bool returnFocus)
    {
        if (_agendaOpen != open && _agendaPanel is { } panel)
        {
            _agendaOpen = open;
            if (!open && !(returnFocus && _toolbar?.FocusSidePanes() == true)) ReleaseFocusBeforeHiding(panel.View);
            panel.View.Hidden = !open;
            if (open) panel.Opened();
            else panel.Closed();
        }
        _agendaOpen = open;
        _toolbar?.SetAgenda(_agenda?.IsAvailable == true, open);
        FollowOutsideClicks();
    }

    private void ReleaseAgenda()
    {
        if (_agenda is null) return;
        _agenda.AvailabilityChanged -= AgendaAvailabilityChanged;
        _agenda.Dispose();
        _agenda = null;
    }

    private async Task RefreshWhatsNewAsync()
    {
        try
        {
            var service = _services.GetService<IWhatsNewService>();
            var presenter = _services.GetService<IWhatsNewPresenter>();
            bool show = service is not null && presenter is not null && await service.ShouldShowShellEntryAsync();
            await Dispatcher.ExecuteOnUIThread(() => _toolbar?.SetWhatsNewVisible(show));
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private async void ShowWhatsNew()
    {
        try
        {
            if (_services.GetService<IWhatsNewPresenter>() is not { } presenter) return;
            await presenter.ShowAsync();
            _services.GetService<IWhatsNewService>()?.MarkOpenedForCurrentVersion();
            _toolbar?.SetWhatsNewVisible(false);
        }
        catch (Exception exception) { ReportError(exception); }
    }

    #endregion

    private void AttachCommandTarget(IShellCommandTarget? target)
    {
        _commandTarget = target;
        if (target is not null) target.CommandStateChanged += TargetStateChanged;
        TargetStateChanged(this, EventArgs.Empty);
    }

    private void DetachCommandTarget()
    {
        if (_commandTarget is not null) _commandTarget.CommandStateChanged -= TargetStateChanged;
        _commandTarget = null;
        TargetStateChanged(this, EventArgs.Empty);
    }

    private async void TargetStateChanged(object? sender, EventArgs args)
    {
        try
        {
            await Dispatcher.ExecuteOnUIThread(() =>
            {
                _toolbar?.Revalidate();
                CommandStateChanged?.Invoke(this, EventArgs.Empty);
            });
        }
        catch (Exception exception) { ReportError(exception); }
    }

    private void ObserveProvider(IShellMenuProvider? provider)
    {
        if (_provider is not null) _provider.PropertyChanged -= ProviderChanged;
        _provider = provider;
        if (provider is not null) provider.PropertyChanged += ProviderChanged;
        ApplySynchronization();
    }

    private async void ProviderChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (null or "" or nameof(IShellMenuProvider.IsSynchronizationSupported) or nameof(IShellMenuProvider.CanSynchronize)
            or nameof(IShellMenuProvider.SynchronizationState) or nameof(IShellMenuProvider.SynchronizationDescription) or nameof(IShellMenuProvider.SynchronizationToolTip))) return;
        try { await Dispatcher.ExecuteOnUIThread(ApplySynchronization); }
        catch (Exception exception) { ReportError(exception); }
    }

    private void ApplySynchronization()
    {
        var provider = _provider;
        if (provider is null) { _toolbar?.SetSynchronization(false, false, false, null); return; }
        var state = provider.SynchronizationState;
        var tip = state.IsSynchronizing && !string.IsNullOrWhiteSpace(provider.SynchronizationDescription)
            ? provider.SynchronizationDescription
            : provider.SynchronizationToolTip;
        _toolbar?.SetSynchronization(provider.IsSynchronizationSupported, provider.CanSynchronize || state.IsSynchronizing, state.IsSynchronizing, tip);
    }

    private void ObserveTitle(INotifyPropertyChanged? source)
    {
        if (_titleSource is not null) _titleSource.PropertyChanged -= TitleSourceChanged;
        _titleSource = source;
        if (source is not null) source.PropertyChanged += TitleSourceChanged;
    }

    private async void TitleSourceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (null or "" or nameof(IBaseFolderMenuItem.UnreadItemCount) or nameof(IBaseFolderMenuItem.FolderName))) return;
        try { await Dispatcher.ExecuteOnUIThread(UpdateTitle); }
        catch (Exception exception) { ReportError(exception); }
    }

    private async void StateChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (null or "" or nameof(IStatePersistanceService.CoreWindowTitle) or nameof(IStatePersistanceService.AppModeTitle))) return;
        try { await Dispatcher.ExecuteOnUIThread(UpdateTitle); }
        catch (Exception exception) { ReportError(exception); }
    }

    private void ApplyLanguage()
    {
        if (Bindings.IsDisposed) return;
        _sidebar?.ReconfigureVisibleRows();
        _toolbar?.ApplyLanguage();
        UpdateTitle();
    }

    /// <summary>
    /// Window title and subtitle in the unified toolbar: in Mail the selected folder, then its account
    /// and unread count; in the other modes the mode title and whatever the page reports.
    /// </summary>
    private void UpdateTitle()
    {
        if (View.Window is not { } window) return;
        string title;
        string subtitle = string.Empty;
        if (_modes.ActiveMode is WinoApplicationMode.Mail or null && ViewModel.SelectedMenuItem is IBaseFolderMenuItem folder)
        {
            title = folder.FolderName ?? string.Empty;
            var owner = folder is IFolderMenuItem { ParentAccount: { } account }
                ? (string.IsNullOrWhiteSpace(account.Address) ? account.Name : account.Address)
                : folder.AssignedAccountName;
            var unread = folder.ShowUnreadCount && folder.UnreadItemCount > 0 ? string.Format(Translator.UnreadBadges_Folders_UnreadFormat, folder.UnreadItemCount) : null;
            subtitle = string.Join(" · ", new[] { owner, unread }.Where(part => !string.IsNullOrWhiteSpace(part)));
        }
        else
        {
            title = !string.IsNullOrWhiteSpace(_state.AppModeTitle) ? _state.AppModeTitle : "Wino Mail";
            subtitle = _state.CoreWindowTitle ?? string.Empty;
        }
        window.Title = string.IsNullOrWhiteSpace(title) ? "Wino Mail" : title;
        window.Subtitle = subtitle;
        _toolbar?.SetTitle(window.Title, subtitle);
    }

    /// <summary>Reports the start and end of a live window resize.</summary>
    private sealed class LiveResizeView(Action<bool> liveResizeChanged) : NSView
    {
        public override void ViewWillStartLiveResize()
        {
            base.ViewWillStartLiveResize();
            liveResizeChanged(true);
        }

        public override void ViewDidEndLiveResize()
        {
            base.ViewDidEndLiveResize();
            liveResizeChanged(false);
        }
    }

    /// <summary>
    /// A split view whose 1 pt divider stays draggable. It draws nothing while zones float over a theme
    /// backdrop (Windows has no line between pane and content) and the system hairline otherwise.
    /// </summary>
    private sealed class ClearDividerSplitView : NSSplitView
    {
        public ClearDividerSplitView() => WinoStyle.BackdropWatchers.Add(this, static split => split.NeedsDisplay = true);

        public override NSColor DividerColor => WinoStyle.FloatingZones ? NSColor.Clear : NSColor.Separator;

        /// <summary>True while the user drags a divider; NSSplitView tracks the drag inside mouseDown.</summary>
        public bool IsTrackingDivider { get; private set; }

        public override void MouseDown(NSEvent theEvent)
        {
            IsTrackingDivider = true;
            try { base.MouseDown(theEvent); }
            finally { IsTrackingDivider = false; }
        }

        public override void DrawDivider(CoreGraphics.CGRect rect)
        {
            if (WinoStyle.FloatingZones) return;
            NSColor.Separator.SetFill();
            NSGraphics.RectFill(rect);
        }
    }

    protected override void Dispose(bool disposing)
    {
        // Quitting disposes the service scope off the main thread; the AppKit teardown below would throw there and
        // cancel the quit.
        if (disposing && !NSThread.IsMain)
        {
            InvokeOnMainThread(() => Dispose(true));
            return;
        }

        if (disposing)
        {
            DetachCommandTarget();
            ObserveBriefing(null);
            ReleaseAgenda();
            StopFollowingOutsideClicks();
            if (_splitResizeObserver is not null) Foundation.NSNotificationCenter.DefaultCenter.RemoveObserver(_splitResizeObserver);
            _splitResizeObserver = null;
            _sidebar?.Dispose();
        }
        base.Dispose(disposing);
    }
}
