using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Hosting;
using Windows.System;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Core.Domain.Models.Launch;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.ModeSwitcher;
using Wino.Mail.WinUI.Activation;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services;
using Wino.Mail.WinUI.Views;
using Wino.Core.Domain.Messaging.Client.Mails;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Shell;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Mail.WinUI.Views.Mail;
using Wino.Platform.Windows.Services;
using WinUIEx;
using WinRT;

namespace Wino.Mail.WinUI;

public sealed partial class ShellWindow : WindowEx, IWinoShellWindow,
    IWinoFrameProvider,
    IRecipient<ApplicationThemeChanged>,
    IRecipient<InfoBarMessageRequested>,
    IRecipient<InfoBarCloseRequested>,
    IRecipient<TitleBarShellContentUpdated>,
    IRecipient<WinoAccountProfileUpdatedMessage>,
    IRecipient<WinoAccountProfileDeletedMessage>,
    IRecipient<DailyBriefingStateChanged>,
    IRecipient<DailyBriefingOpenRequested>,
    IRecipient<IntelligenceMetadataChanged>,
    IRecipient<WinoIntelligenceAccessChanged>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<WhatsNewOpened>,
    IRecipient<WhatsNewOpenRequested>,
    IRecipient<AccountSynchronizationProgressUpdatedMessage>,
    IRecipient<LanguageChanged>
{
    private bool _allowClose;
    private bool _suppressSessionLock;
    private string _cachedModeTitle = string.Empty;
    private string _cachedSubtitle = string.Empty;

    /// <summary>The mode this window was opened for. Settings does not replace it.</summary>
    public WinoApplicationMode HomeMode { get; private set; } = WinoApplicationMode.Mail;

    /// <summary>The mode on screen, including Settings.</summary>
    public WinoApplicationMode DisplayedMode { get; private set; } = WinoApplicationMode.Mail;

    internal string CachedModeTitle => _cachedModeTitle;
    internal string CachedSubtitle => _cachedSubtitle;
    public IStatePersistanceService StatePersistanceService { get; } = WinoApplication.Current.Services.GetService<IStatePersistanceService>() ?? throw new Exception("StatePersistanceService not registered in DI container.");
    public IPreferencesService PreferencesService { get; } = WinoApplication.Current.Services.GetService<IPreferencesService>() ?? throw new Exception("PreferencesService not registered in DI container.");
    private WindowsShellPreferences ShellPreferences { get; } = WinoApplication.Current.Services.GetService<WindowsShellPreferences>() ?? throw new Exception("WindowsShellPreferences not registered in DI container.");
    public INavigationService NavigationService { get; } = WinoApplication.Current.Services.GetService<INavigationService>() ?? throw new Exception("NavigationService not registered in DI container.");
    private IMailDialogService MailDialogService { get; } = WinoApplication.Current.Services.GetRequiredService<IMailDialogService>();
    private IWinoAccountProfileService WinoAccountProfileService { get; } = WinoApplication.Current.Services.GetRequiredService<IWinoAccountProfileService>();
    private IWinoAccountIntelligenceSnapshotService EntitlementService { get; } = WinoApplication.Current.Services.GetRequiredService<IWinoAccountIntelligenceSnapshotService>();
    private ILocalIntelligenceService LocalIntelligenceService { get; } = WinoApplication.Current.Services.GetRequiredService<ILocalIntelligenceService>();
    private IWhatsNewService WhatsNewService { get; } = WinoApplication.Current.Services.GetRequiredService<IWhatsNewService>();
    private IWinoWindowManager WindowManager { get; } = WinoApplication.Current.Services.GetRequiredService<IWinoWindowManager>();
    private IRelayHealth? RelayHealth { get; } = WinoApplication.Current.Services.GetService<IRelayHealth>();
    private IAppLockService AppLockService { get; }

    private bool _isAppLocked;
    private Action? _pendingUnlockContinuation;
    private TaskCompletionSource? _pendingUnlockCompletion;
    private bool _isDailyBriefingOpenPending;
    private bool _isWhatsNewPending;

    private bool _calendarReminderServerStartAttempted;
    private ITitleBarSearchHost? _activeTitleBarSearchHost;
    private IShellMenuProvider? _activeSynchronizationProvider;
    private float? _shellTitleOpacity;
    private const double ShellTitleSynchronizationButtonInset = 40;
    private bool _isBackButtonVisibilityReady;
    private bool _isSynchronizingTitleBarSearch;
    private bool _hasDailyBriefingAccess;
    private ISearchHistoryService SearchHistoryService { get; } = WinoApplication.Current.Services.GetRequiredService<ISearchHistoryService>();
    private bool _isPreparedForClose;
    private bool _isCloseRequestInProgress;
    private readonly Microsoft.UI.Xaml.Input.PointerEventHandler _pointerPressedHandler;

    public ShellWindow(IAppLockService appLockService)
    {
        AppLockService = appLockService;
        var startingMode = StatePersistanceService.ApplicationMode;
        if (startingMode == WinoApplicationMode.Settings)
            startingMode = WinoApplicationMode.Mail;
        HomeMode = startingMode;
        DisplayedMode = startingMode;
        InitializeComponent();
        RegisterModeAccelerators();
        ShellPreferences.SeparateModeWindowsChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateSeparateModeChrome);
        UpdateSeparateModeChrome();
        DailyBriefingPaneItem.Label = Translator.DailyBriefing_Menu;
        AgendaPaneItem.Label = Translator.AgendaPane_Title;

        // Use the same root as NewThemeService. A local theme on ShellRoot would override
        // later changes to the outer WinUIEx content root instead of inheriting them.
        var configuration = WinoApplication.Current.Services.GetRequiredService<IConfigurationService>();
        GetRootContent().RequestedTheme = configuration.Get(UnderlyingThemeService.SelectedAppThemeKey, ApplicationElementTheme.Default).ToWindowsElementTheme();

        _pointerPressedHandler = OnPointerPressed;
        RegisterRecipients();
        StatePersistanceService.StatePropertyChanged += StatePersistenceServiceChanged;
        PreferencesService.PreferenceChanged += PreferencesServiceChanged;

        // A lock session lasts as long as this window. Decided before any shell content can load.
        _isAppLocked = AppLockService.IsLocked;
        AppLockService.StateChanged += AppLockServiceStateChanged;

        MinWidth = 420;
        MinHeight = 420;
        ConfigureTitleBar();
        UpdateShellTitles();
        UpdateWinoAccountButtonVisibility();
        ApplyTitleBarSearchHost();
        ApplyShellSynchronizationProvider();

        if (_isAppLocked)
            ShowAppLock();

        _ = RefreshDailyBriefingStateAsync();
        _ = RefreshWhatsNewButtonAsync();
        if (!_isAppLocked)
            _ = ShowRelayIntroductionTipIfPendingAsync();
        AttachRelayFallbackIndicator();
        _ = EntitlementService.RefreshEntitlementAsync();

        // Handle window closing event for terminate vs background/tray behavior.
        Closed += OnWindowClosed;
        Activated += OnWindowActivated;

        // Use the AppWindow.Closing event to handle the close request
        AppWindow.Closing += OnAppWindowClosing;

        // Register global mouse button listener for back button
        RegisterMouseBackButtonListener();

        this.SetIcon("Assets/Wino_Icon.ico");

        AttachTitleBarWidthStates();
    }

    /// <summary>
    /// The adaptive triggers live in XAML; applying their result does not. A VisualState Setter can
    /// only reach a named element in its own namescope, and everything the width states have to
    /// touch sits inside the TitleBar's template, so the state change is forwarded here instead.
    /// </summary>
    private void AttachTitleBarWidthStates()
    {
        var group = VisualStateManager.GetVisualStateGroups(TitleBarStateHost).FirstOrDefault(x => x.Name == "TitleBarWidthStates");
        if (group is null) return;

        // The triggers move CurrentState on their own, but the change notification is not something
        // to lean on here, so the state is also re-read after every resize and after load.
        group.CurrentStateChanged += (_, e) => ApplyTitleBarWidthState(e.NewState?.Name);
        TitleBarStateHost.Loaded += (_, _) => ApplyTitleBarWidthState(group.CurrentState?.Name);
        ShellRoot.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => ApplyTitleBarWidthState(group.CurrentState?.Name));
    }

    private void ApplyTitleBarWidthState(string? stateName)
    {
        var isCompact = stateName is not null and not "WideTitleBarState";

        ShellTitleHost.Visibility = stateName == "MinimalTitleBarState" ? Visibility.Collapsed : Visibility.Visible;
        TitleBarSearchBox.IsCompact = isCompact;

        // The wide field contracts with the title bar before switching to the compact icon. The icon
        // is the whole control in compact mode, so the wide layout's width floor must then disappear.
        TitleBarSearchBox.MinWidth = isCompact ? 0 : 210;
        TitleBarSearchBox.MaxWidth = isCompact ? 48 : 390;
        TitleBarSearchBox.HorizontalAlignment = isCompact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
    }

    private void ConfigureTitleBar()
    {
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;

        // Apply initial theme colors
        var themeService = WinoApplication.Current.Services.GetService<INewThemeService>();
        if (themeService != null)
        {
            var underlyingThemeService = WinoApplication.Current.Services.GetService<IUnderlyingThemeService>();
            if (underlyingThemeService != null)
            {
                UpdateTitleBarColors(underlyingThemeService.IsUnderlyingThemeDark());
            }
        }
    }

    private void RegisterMouseBackButtonListener()
    {
        // Subscribe to pointer pressed events on the root content
        if (Content is UIElement rootElement)
        {
            rootElement.AddHandler(UIElement.PointerPressedEvent, _pointerPressedHandler, true);
        }
    }

    private void OnPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // Check if it's the back button (XButton1)
        var pointerPoint = e.GetCurrentPoint(null);
        var properties = pointerPoint.Properties;

        // XButton1 is the back button on most mice
        if (properties.IsXButton1Pressed && !_isAppLocked)
        {
            // Call GoBack on NavigationService
            NavigationService.GoBack();
            e.Handled = true;
        }
    }

    public void HandleAppActivation(string? launchArguments, string? tileId = null, string? appId = null)
    {
        var targetMode = AppModeActivationResolver.Resolve(launchArguments, tileId, appId, WinoApplicationMode.Mail);

        // A Start icon or toast for another mode opens that mode's window and leaves this one alone.
        if (ShellPreferences.IsSeparateModeWindowsEnabled
            && targetMode != WinoApplicationMode.Settings
            && targetMode != HomeMode
            && Application.Current is App app)
        {
            TryCreateMailFolderLaunchRequest(launchArguments, out var launchedFolder);
            _ = OpenRequestedModeWindowAsync(app, targetMode, launchedFolder);
            return;
        }

        if (!ShellPreferences.IsSeparateModeWindowsEnabled || targetMode == HomeMode)
            WindowAppUserModelIdHelper.TrySet(this, AppEntryConstants.GetAppUserModelId(targetMode == WinoApplicationMode.Settings ? HomeMode : targetMode));

        if (TryCreateMailFolderLaunchRequest(launchArguments, out var folderLaunchRequest))
        {
            _ = RunWhenUnlockedAsync(() => ActivateThisShell(targetMode, new ShellModeActivationContext
            {
                Parameter = folderLaunchRequest
            }));

            return;
        }

        _ = RunWhenUnlockedAsync(() => ActivateThisShell(targetMode, null));
    }

    private void ActivateThisShell(WinoApplicationMode mode, ShellModeActivationContext? context)
    {
        if (NavigationService is NavigationService navigation)
            navigation.ActivateShellWindow(this, mode, context);
        else
            NavigationService.RestoreShell(mode, context ?? new ShellModeActivationContext());
    }

    internal void AssignHomeMode(WinoApplicationMode mode)
    {
        if (mode == WinoApplicationMode.Settings)
            return;

        HomeMode = mode;
        if (DisplayedMode == WinoApplicationMode.Settings)
            return;

        DisplayedMode = mode;
    }

    internal void NoteDisplayedMode(WinoApplicationMode mode)
    {
        var changed = DisplayedMode != mode;
        DisplayedMode = mode;
        if (mode != WinoApplicationMode.Settings)
            HomeMode = mode;

        if (changed && ShellPreferences.IsSeparateModeWindowsEnabled)
            SidePaneHost.Close();

        if (ShellPreferences.IsSeparateModeWindowsEnabled)
            RefreshBackButtonVisibility();
    }

    private static async Task OpenRequestedModeWindowAsync(App app, WinoApplicationMode mode, object? parameter)
    {
        try
        {
            await app.OpenModeWindowAsync(mode, activationParameter: parameter);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Could not open the {Mode} window.", mode);
        }
    }

    private bool OtherShellWindowsExist()
        => WindowManager.GetWindows(WinoWindowKind.Shell).Any(window => !ReferenceEquals(window, this));

    private void RegisterModeAccelerators()
    {
        AddModeAccelerator(VirtualKey.Number1, WinoApplicationMode.Mail);
        AddModeAccelerator(VirtualKey.Number2, WinoApplicationMode.Calendar);
        AddModeAccelerator(VirtualKey.Number3, WinoApplicationMode.Contacts);
        AddModeAccelerator(VirtualKey.Number4, WinoApplicationMode.Tasks);
    }

    private void AddModeAccelerator(VirtualKey key, WinoApplicationMode mode)
    {
        if (Content is not UIElement root)
            return;

        var accelerator = new KeyboardAccelerator
        {
            Key = key,
            Modifiers = VirtualKeyModifiers.Control
        };
        accelerator.Invoked += (_, args) =>
        {
            if (_isAppLocked || _isPreparedForClose)
                return;

            if (IsTextEntry(FocusManager.GetFocusedElement(root.XamlRoot)))
                return;

            args.Handled = true;
            NavigationService.ChangeApplicationMode(mode);
        };
        root.KeyboardAccelerators.Add(accelerator);
    }

    [DynamicWindowsRuntimeCast(typeof(TextBox))]
    [DynamicWindowsRuntimeCast(typeof(RichEditBox))]
    [DynamicWindowsRuntimeCast(typeof(AutoSuggestBox))]
    [DynamicWindowsRuntimeCast(typeof(NumberBox))]
    [DynamicWindowsRuntimeCast(typeof(PasswordBox))]
    [DynamicWindowsRuntimeCast(typeof(ComboBox))]
    [DynamicWindowsRuntimeCast(typeof(Wino.Tuval.WinUI.MailView))]
    private static bool IsTextEntry(object? focused)
    {
        if (focused is TextBox or RichEditBox or AutoSuggestBox or NumberBox or PasswordBox or ComboBox)
            return true;

        return focused is Wino.Tuval.WinUI.MailView { IsEditing: true };
    }

    #region App lock

    public bool IsAppLocked => _isAppLocked;

    public Task RunWhenUnlockedAsync(Action continuation)
    {
        if (!_isAppLocked)
        {
            continuation();
            return Task.CompletedTask;
        }

        // Only the latest request runs after the unlock. The replaced request's task is left pending on purpose, so the
        // caller awaiting it never resumes its follow-up navigation over the newer one.
        _pendingUnlockContinuation = continuation;
        _pendingUnlockCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _pendingUnlockCompletion.Task;
    }

    public Task WhenUnlockedAsync()
    {
        if (!_isAppLocked)
            return Task.CompletedTask;

        _pendingUnlockCompletion ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return _pendingUnlockCompletion.Task;
    }

    private void ShowAppLock()
    {
        ApplyAppLockChrome();
        WindowCleanupHelper.ClearNavigationStack(MainShellFrame);
        MainShellFrame.Navigate(typeof(AppLockScreenPage), null, new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo());

        // The frame creates the page; it is handed the service before its first layout pass loads it.
        if (MainShellFrame.Content is AppLockScreenPage lockScreen)
            lockScreen.AppLockService = AppLockService;
    }

    /// <summary>
    /// While locked, the title bar keeps only the window title and caption buttons: no search, synchronization,
    /// account, briefing or What's New entries, and no subtitle that could name a folder or an account.
    /// </summary>
    private void ApplyAppLockChrome()
    {
        var unlockedVisibility = _isAppLocked ? Visibility.Collapsed : Visibility.Visible;

        ShellTitleBar.IsPaneToggleButtonVisible = !_isAppLocked;
        TitleBarSearchBox.Visibility = unlockedVisibility;
        TitleBarRightHeaderPanel.Visibility = unlockedVisibility;
        ShellSubtitleText.Visibility = unlockedVisibility;
        ShellTitleText.Margin = new Thickness(_isAppLocked ? 16 : 0, 0, 0, 0);

        // The side pane manages its own visibility; it stays closed because nothing can open it while locked.
        if (_isAppLocked)
        {
            SidePaneHost.Close();
            RelayIntroductionTip.IsOpen = false;
        }

        UpdateShellTitles();
        RefreshBackButtonVisibility();

        if (ShellTitleBar.IsLoaded)
            ShellTitleBar.RecomputeDragRegions();
    }

    private void AppLockServiceStateChanged(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(() =>
        {
            if (_isPreparedForClose)
                return;

            if (_isAppLocked && !AppLockService.IsLocked)
                CompleteAppUnlock();
            else if (!_isAppLocked && AppLockService.IsLocked)
                LockOpenWindow();
        });

    /// <summary>The session was locked while this window is open (Lock Wino now in the command palette).</summary>
    private void LockOpenWindow()
    {
        _isAppLocked = true;
        ShowAppLock();
    }

    private void CompleteAppUnlock()
    {
        var continuation = _pendingUnlockContinuation;
        var completion = _pendingUnlockCompletion;
        _pendingUnlockContinuation = null;
        _pendingUnlockCompletion = null;
        _isAppLocked = false;

        ApplyAppLockChrome();

        try
        {
            if (continuation != null)
                continuation();
            else if (ShellPreferences.IsSeparateModeWindowsEnabled)
                ActivateThisShell(HomeMode, new ShellModeActivationContext { IsInitialActivation = true });
            else
                NavigationService.RestoreShell(WinoApplicationMode.Mail);

            completion?.TrySetResult();
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The shell could not be restored after the app lock was unlocked.");
            completion?.TrySetException(exception);
        }

        if (!ShellInfoBar.IsOpen && _pendingInfoBarMessages.TryDequeue(out var infoBarMessage))
            ShowInfoBarMessage(infoBarMessage);

        _ = ShowRelayIntroductionTipIfPendingAsync();

        if (_isWhatsNewPending)
        {
            _isWhatsNewPending = false;
            _ = ShowWhatsNewAsync();
        }

        if (_isDailyBriefingOpenPending)
        {
            _isDailyBriefingOpenPending = false;
            Receive(new DailyBriefingOpenRequested());
        }
    }

    #endregion

    private static bool TryCreateMailFolderLaunchRequest(string? launchArguments, out MailFolderLaunchRequest? request)
    {
        request = null;

        var arguments = NotificationArguments.Parse(launchArguments);

        if (!arguments.TryGetValue(Constants.JumpListActionKey, out var action) ||
            !string.Equals(action, Constants.JumpListOpenMailFolderAction, StringComparison.Ordinal) ||
            !arguments.TryGetValue(Constants.JumpListAccountIdKey, out var accountIdString) ||
            !arguments.TryGetValue(Constants.JumpListFolderIdKey, out var folderIdString) ||
            !Guid.TryParse(accountIdString, out var accountId) ||
            !Guid.TryParse(folderIdString, out var folderId))
        {
            return false;
        }

        request = new MailFolderLaunchRequest(accountId, folderId);
        return true;
    }

    public Microsoft.UI.Xaml.Controls.TitleBar GetTitleBar() => ShellTitleBar;

    public Frame GetMainFrame() => MainShellFrame;

    public Frame? GetFrame(NavigationReferenceFrame frameType)
        => frameType == NavigationReferenceFrame.ShellFrame ? MainShellFrame : null;

    [DynamicWindowsRuntimeCast(typeof(Grid))]
    public FrameworkElement GetRootContent() => Content as Grid ?? throw new Exception("RootContent is not a Grid or empty.");

    private void BackButtonClicked(Microsoft.UI.Xaml.Controls.TitleBar sender, object args)
    {
        if (_isAppLocked)
            return;

        if (NavigationService.CanGoBack())
        {
            NavigationService.GoBack();
            return;
        }

        // Settings replaced this window's mode. The mode switcher is hidden, so Back is the way home.
        if (ShellPreferences.IsSeparateModeWindowsEnabled && DisplayedMode == WinoApplicationMode.Settings)
            ActivateThisShell(HomeMode, null);
    }

    private void MainFrameNavigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (!_calendarReminderServerStartAttempted)
        {
            _calendarReminderServerStartAttempted = true;
            _ = StartCalendarReminderServerAsync();
        }

        if (ShellInfoBar.IsOpen && IsKeptUntilClosed(_shownInfoBarMessage) && _shownInfoBarMessage is { } kept)
            CloseInfoBarMessage(kept.CloseKey);

        _isBackButtonVisibilityReady = true;
        ApplyTitleBarSearchHost();
        ApplyShellSynchronizationProvider();
        RefreshBackButtonVisibility();
    }

    private async Task StartCalendarReminderServerAsync()
    {
        try
        {
            var reminderServer = WinoApplication.Current.Services.GetService<ICalendarReminderServer>();
            if (reminderServer != null)
            {
                await reminderServer.StartAsync();
            }

            // Reminders of the coming days are handed to Windows so they also fire while Wino is closed.
            var toastScheduler = WinoApplication.Current.Services.GetService<CalendarReminderToastScheduler>();
            if (toastScheduler != null)
            {
                await toastScheduler.StartAsync();
            }
        }
        catch (Exception ex)
        {
            _calendarReminderServerStartAttempted = false;
            Serilog.Log.Error(ex, "Failed to start calendar reminder server.");
        }
    }

    private void PaneButtonClicked(Microsoft.UI.Xaml.Controls.TitleBar sender, object args)
    {
        if (_isAppLocked)
            return;

        if (MainShellFrame.Content is WinoAppShell shellPage)
        {
            shellPage.ToggleNavigationPane();
            return;
        }

        PreferencesService.IsNavigationPaneOpened = !PreferencesService.IsNavigationPaneOpened;
    }

    public void Receive(TitleBarShellContentUpdated message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ApplyTitleBarSearchHost();
            ApplyShellSynchronizationProvider();
            RefreshBackButtonVisibility();
        });
    }

    public void Receive(ApplicationThemeChanged message)
    {
        DispatcherQueue.TryEnqueue(() => UpdateTitleBarColors(message.IsUnderlyingThemeDark));
    }

    // The title bar binds Translator strings once; re-read them in the new language.
    public void Receive(LanguageChanged message)
    {
        DispatcherQueue.TryEnqueue(Bindings.Update);
    }

    public void Receive(InfoBarMessageRequested message)
    {
        DispatcherQueue.TryEnqueue(() => ShowInfoBarMessage(message));
    }

    public void Receive(InfoBarCloseRequested message)
    {
        DispatcherQueue.TryEnqueue(() => CloseInfoBarMessage(message.CloseKey));
    }

    public void Receive(WinoAccountProfileUpdatedMessage message)
    {
        DispatcherQueue.TryEnqueue(() => UpdateWinoAccountState(message.Account));
        _ = RefreshDailyBriefingStateAsync();
    }

    public void Receive(WinoAccountProfileDeletedMessage message)
    {
        DispatcherQueue.TryEnqueue(() => UpdateWinoAccountState(null));
        _ = RefreshDailyBriefingStateAsync();
    }

    public async void Receive(DailyBriefingStateChanged message) => await RefreshDailyBriefingStateAsync();

    public void Receive(DailyBriefingOpenRequested message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_isAppLocked)
            {
                _isDailyBriefingOpenPending = true;
                return;
            }

            _ = OpenDailyBriefingPaneAsync();
        });
    }

    /// <summary>Freshly imported artifacts can make the briefing unseen again, so the badge is re-evaluated.</summary>
    public async void Receive(IntelligenceMetadataChanged message)
    {
        if (!message.IsLocalOnly)
            await RefreshDailyBriefingStateAsync();
    }

    public async void Receive(WinoIntelligenceAccessChanged message) => await RefreshDailyBriefingStateAsync();

    public void Receive(WinoIntelligenceEntitlementChanged message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            _hasDailyBriefingAccess = message.Entitlement.CanAccessSurfaces;
            if (!_hasDailyBriefingAccess)
            {
                SidePaneHost.Close(ShellSidePaneKind.DailyBriefing);
                DailyBriefingPaneItem.HasBadge = false;
            }

            RefreshDailyBriefingButtonVisibility();
            SynchronizeTitleBarSearchBox();
        });

        if (message.Entitlement.CanAccessSurfaces)
            _ = RefreshDailyBriefingStateAsync();
    }

    public void Receive(WhatsNewOpened message)
        => DispatcherQueue.TryEnqueue(() => WhatsNewButton.Visibility = Visibility.Collapsed);

    /// <summary>
    /// An install that already had accounts when instant push arrived gets one teaching tip, anchored to the Wino Account
    /// button. The service keeps such installs on timer-based sync until the user turns instant push on; fresh installs
    /// start on it and never see the tip.
    /// </summary>
    private async Task ShowRelayIntroductionTipIfPendingAsync()
    {
        try
        {
            var introduction = WinoApplication.Current.Services.GetRequiredService<IRelayIntroductionService>();
            if (!await introduction.IsIntroductionPendingAsync().ConfigureAwait(false))
                return;

            DispatcherQueue.TryEnqueue(OpenRelayIntroductionTip);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The instant push introduction check failed.");
        }
    }

    private void OpenRelayIntroductionTip()
    {
        if (_isAppLocked)
            return;

        // Anchored to the account button when it is shown; otherwise the tip opens in the top right corner of the window.
        if (WinoAccountButton.Visibility == Visibility.Visible)
        {
            RelayIntroductionTip.Target = WinoAccountButton;
        }
        else
        {
            RelayIntroductionTip.Target = null;
            RelayIntroductionTip.PreferredPlacement = TeachingTipPlacementMode.TopRight;
        }

        // The colorful style's Flash glyph (amber accent), whatever icon style the user picked.
        var isDark = ShellRoot.ActualTheme == ElementTheme.Dark;
        RelayIntroductionTip.IconSource = new FontIconSource
        {
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(isDark
                ? "ms-appx:///Assets/WinoIconsColor-Dark.ttf#WinoIconsColorDark"
                : "ms-appx:///Assets/WinoIconsColor-Light.ttf#WinoIconsColorLight"),
            Glyph = WinoIconGlyphs.GetGlyph(WinoIconGlyph.Flash)
        };

        RelayIntroductionTip.IsOpen = true;

        // The tip does not take focus, so screen readers would not notice it without a notification.
        var peer = FrameworkElementAutomationPeer.FromElement(RelayIntroductionTip)
            ?? FrameworkElementAutomationPeer.CreatePeerForElement(RelayIntroductionTip);
        peer?.RaiseNotificationEvent(
            AutomationNotificationKind.Other,
            AutomationNotificationProcessing.ImportantMostRecent,
            $"{Translator.RelayIntroduction_TipTitle}. {Translator.RelayIntroduction_TipSubtitle}",
            "ShellRelayIntroductionTip");
    }

    private void RelayIntroductionTipEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!RelayIntroductionTip.IsOpen)
            return;

        RelayIntroductionTip.IsOpen = false;
        WinoApplication.Current.Services.GetRequiredService<IRelayIntroductionService>().DismissIntroduction();
        args.Handled = true;
    }

    /// <summary>
    /// Coming to the foreground is a moment where a stalled relay registration or socket deserves another try. The
    /// coordinator decides whether anything is stalled and throttles repeated activations.
    /// </summary>
    private void OnWindowActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == Microsoft.UI.Xaml.WindowActivationState.Deactivated)
            return;

        WinoApplication.Current.Services.GetService<ISyncCoordinator>()?.RequestRelayRetry(Wino.Core.Domain.Enums.RelayRetryTrigger.Foreground);

        // The focused mode is the one a later launch and a toast treat as current. Titles stay the
        // ones this window already showed, so focusing Calendar does not retitle Mail.
        if (ShellPreferences.IsSeparateModeWindowsEnabled && !_isAppLocked && StatePersistanceService.ApplicationMode != DisplayedMode)
        {
            StatePersistanceService.ApplicationMode = DisplayedMode;
            StatePersistanceService.CoreWindowTitle = _cachedSubtitle;
            StatePersistanceService.AppModeTitle = string.IsNullOrEmpty(_cachedModeTitle)
                ? StatePersistanceService.AppModeTitle
                : _cachedModeTitle;
        }
    }

    private void AttachRelayFallbackIndicator()
    {
        if (RelayHealth is null)
            return;

        RelayHealth.Changed += RelayHealthChanged;
        UpdateRelayFallbackIndicator();
    }

    private void RelayHealthChanged(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(UpdateRelayFallbackIndicator);

    private void UpdateRelayFallbackIndicator()
        => RelayFallbackIndicator.Visibility = RelayHealth?.IsFallbackActive == true ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Closing the tip ends the introduction; the Notifications page keeps the setting reachable.</summary>
    private void RelayIntroductionTipCloseClicked(TeachingTip sender, object args)
        => WinoApplication.Current.Services.GetRequiredService<IRelayIntroductionService>().DismissIntroduction();

    private void RelayIntroductionTipActionClicked(TeachingTip sender, object args)
    {
        sender.IsOpen = false;
        WinoApplication.Current.Services.GetRequiredService<IRelayIntroductionService>().DismissIntroduction();

        // Settings > Notifications, which turns instant push on and shows the privacy policy when it is not accepted.
        WinoApplication.Current.Services.GetRequiredService<INavigationService>().Navigate(
            WinoPage.SettingsPage,
            new SettingsPageActivationContext(WinoPage.NotificationSettingsPage, new NotificationSettingsNavigationContext(OfferInstantPush: true)));
    }

    /// <summary>The button stays until the window has been opened once for the running version.</summary>
    private async Task RefreshWhatsNewButtonAsync()
    {
        try
        {
            var shouldShow = await WhatsNewService.ShouldShowShellEntryAsync().ConfigureAwait(false);
            DispatcherQueue.TryEnqueue(() => WhatsNewButton.Visibility = shouldShow ? Visibility.Visible : Visibility.Collapsed);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to refresh the What's New title-bar button.");
        }
    }

    private async void WhatsNewButtonClicked(object sender, RoutedEventArgs e)
        => await ShowWhatsNewAsync();

    public void Receive(WhatsNewOpenRequested message)
        => DispatcherQueue.TryEnqueue(async () =>
        {
            if (_isAppLocked)
            {
                _isWhatsNewPending = true;
                return;
            }

            await ShowWhatsNewAsync();
        });

    private async Task ShowWhatsNewAsync()
    {
        await WindowManager.ShowThemedWindowAsync(WinoWindowKind.WhatsNew, () => new WhatsNewWindow());

        WhatsNewService.MarkOpenedForCurrentVersion();
        WeakReferenceMessenger.Default.Send(new WhatsNewOpened());
    }

    private async void SidePaneSwitcherItemInvoked(object? sender, WinoModeSwitcherItemInvokedEventArgs e)
    {
        var kind = ReferenceEquals(e.Item, AgendaPaneItem) ? ShellSidePaneKind.Agenda : ShellSidePaneKind.DailyBriefing;

        await SidePaneHost.ToggleAsync(kind);
        SyncSidePaneToggleButtons();
    }

    private async Task OpenDailyBriefingPaneAsync()
    {
        await SidePaneHost.OpenAsync(ShellSidePaneKind.DailyBriefing);
        SyncSidePaneToggleButtons();
    }

    private void SidePaneHostActivePaneChanged(object? sender, EventArgs e) => SyncSidePaneToggleButtons();

    private void SidePaneHostPaneAvailabilityChanged(object? sender, EventArgs e) => RefreshAgendaButtonVisibility();

    private void SidePaneHostPaneDismissedByKeyboard(object? sender, ShellSidePaneKind kind)
    {
        SidePaneSwitcher.FocusItem(kind == ShellSidePaneKind.Agenda ? AgendaPaneItem : DailyBriefingPaneItem);
    }

    private void SyncSidePaneToggleButtons()
    {
        SidePaneSwitcher.SelectedItem = SidePaneHost.ActivePane switch
        {
            ShellSidePaneKind.DailyBriefing => DailyBriefingPaneItem,
            ShellSidePaneKind.Agenda => AgendaPaneItem,
            _ => null,
        };
    }

    private void RefreshAgendaButtonVisibility()
    {
        var isOffered = SidePaneHost.IsAvailable(ShellSidePaneKind.Agenda);

        AgendaPaneItem.IsVisible = isOffered;
        RefreshSidePaneSwitcherVisibility();
        if (!isOffered)
            SidePaneHost.Close(ShellSidePaneKind.Agenda);
    }

    private async Task RefreshDailyBriefingStateAsync()
    {
        try
        {
            var entitlement = await EntitlementService.GetEntitlementAsync().ConfigureAwait(false);
            var hasAccess = entitlement.CanAccessSurfaces;
            var eligible = hasAccess
                ? await LocalIntelligenceService.GetEligibleAccountsAsync().ConfigureAwait(false)
                : [];
            var unseen = eligible.Count > 0
                ? await LocalIntelligenceService.GetUnseenStateAsync().ConfigureAwait(false)
                : new DailyBriefingUnseenState(false, null);
            DispatcherQueue.TryEnqueue(() =>
            {
                _hasDailyBriefingAccess = hasAccess;
                DailyBriefingPaneItem.HasBadge = unseen.HasUnseenContent;
                RefreshDailyBriefingButtonVisibility();
            });
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to refresh the Daily Briefing title-bar state.");
            DispatcherQueue.TryEnqueue(() =>
            {
                _hasDailyBriefingAccess = false;
                DailyBriefingPaneItem.HasBadge = false;
                RefreshDailyBriefingButtonVisibility();
            });
        }
    }

    private void RefreshDailyBriefingButtonVisibility()
    {
        DailyBriefingPaneItem.IsVisible = _hasDailyBriefingAccess;
        RefreshSidePaneSwitcherVisibility();
    }

    private void RefreshSidePaneSwitcherVisibility()
        => SidePaneSwitcher.Visibility = DailyBriefingPaneItem.IsVisible || AgendaPaneItem.IsVisible
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void UpdateTitleBarColors(bool isDarkTheme)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AppWindow == null) return;

            SystemCaptionButtonColorHelper.Apply(AppWindow.TitleBar, isDarkTheme);
        });
    }

    private void ApplyTitleBarSearchHost()
    {
        if (ReferenceEquals(_activeTitleBarSearchHost, ResolveActiveTitleBarSearchHost()))
        {
            SynchronizeTitleBarSearchBox();
            return;
        }
        ClearPageSearchBindings();
        if (_activeTitleBarSearchHost is IMailTitleBarSearchHost previousMailHost)
            previousMailHost.SearchTextReplaced -= OnTitleBarSearchTextReplaced;
        _activeTitleBarSearchHost = ResolveActiveTitleBarSearchHost();
        if (_activeTitleBarSearchHost is IMailTitleBarSearchHost mailSearchHost)
            mailSearchHost.SearchTextReplaced += OnTitleBarSearchTextReplaced;
        if (_activeTitleBarSearchHost is BasePage page)
        {
            TitleBarSearchBox.SetBinding(Wino.Mail.Controls.SearchBar.WinoSearchBar.HeaderFlyoutProperty,
                new Binding { Source = page, Path = new PropertyPath(nameof(BasePage.HeaderFlyout)), Mode = BindingMode.OneWay });
            TitleBarSearchBox.SetBinding(Wino.Mail.Controls.SearchBar.WinoSearchBar.FilterFlyoutProperty,
                new Binding { Source = page, Path = new PropertyPath(nameof(BasePage.FilterFlyout)), Mode = BindingMode.OneWay });
            TitleBarSearchBox.SetBinding(Wino.Mail.Controls.SearchBar.WinoSearchBar.SelectedHeaderButtonTitleProperty,
                new Binding { Source = page, Path = new PropertyPath(nameof(BasePage.SelectedHeaderButtonTitle)), Mode = BindingMode.OneWay });
            TitleBarSearchBox.SetBinding(Wino.Mail.Controls.SearchBar.WinoSearchBar.ShowsScopeAndReachProperty,
                new Binding { Source = page, Path = new PropertyPath(nameof(BasePage.ShowsSearchScopeAndReach)), Mode = BindingMode.OneWay });
        }
        SynchronizeTitleBarSearchBox(resetReach: true);
    }

    private void ClearPageSearchBindings()
    {
        TitleBarSearchBox.HeaderFlyout?.Hide();
        TitleBarSearchBox.FilterFlyout?.Hide();
        TitleBarSearchBox.ClearValue(Wino.Mail.Controls.SearchBar.WinoSearchBar.HeaderFlyoutProperty);
        TitleBarSearchBox.ClearValue(Wino.Mail.Controls.SearchBar.WinoSearchBar.FilterFlyoutProperty);
        TitleBarSearchBox.ClearValue(Wino.Mail.Controls.SearchBar.WinoSearchBar.SelectedHeaderButtonTitleProperty);
        TitleBarSearchBox.ClearValue(Wino.Mail.Controls.SearchBar.WinoSearchBar.ShowsScopeAndReachProperty);
    }

    private void StatePersistenceServiceChanged(object? sender, string propertyName)
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            var enqueued = DispatcherQueue.TryEnqueue(() => StatePersistenceServiceChanged(sender, propertyName));
            if (!enqueued)
                throw new InvalidOperationException("Could not marshal shell state changes onto the UI thread.");

            return;
        }

        if (!ShellPreferences.IsSeparateModeWindowsEnabled
            && propertyName == nameof(IStatePersistanceService.ApplicationMode)
            && StatePersistanceService.ApplicationMode != WinoApplicationMode.Settings)
        {
            HomeMode = StatePersistanceService.ApplicationMode;
            DisplayedMode = StatePersistanceService.ApplicationMode;
        }

        if (!AcceptsGlobalShellState())
            return;

        if (propertyName is nameof(IStatePersistanceService.AppModeTitle)
            or nameof(IStatePersistanceService.CoreWindowTitle))
        {
            UpdateShellTitles();
        }

        // A side pane floats over the page it was opened on. A mode switch replaces that page,
        // so the pane closes instead of hanging over the new one. Separate mode windows close
        // their own pane when their displayed mode changes.
        if (propertyName == nameof(IStatePersistanceService.ApplicationMode) && !ShellPreferences.IsSeparateModeWindowsEnabled)
        {
            SidePaneHost.Close();

            var applicationMode = StatePersistanceService.ApplicationMode;

            // Settings belongs to whichever app entry opened it. The three primary modes,
            // however, must follow their own taskbar entries even when switched in-app, unless the
            // user chose to keep the taskbar icon fixed across mode switches.
            if (applicationMode != WinoApplicationMode.Settings && !ShellPreferences.IsAppModeTaskbarIconSwitchDisabled)
            {
                WindowAppUserModelIdHelper.TrySet(this, AppEntryConstants.GetAppUserModelId(applicationMode));
            }
        }

        if (propertyName == nameof(IStatePersistanceService.ApplicationMode) ||
            propertyName == nameof(IStatePersistanceService.IsReadingMail) ||
            propertyName == nameof(IStatePersistanceService.IsReaderNarrowed) ||
            propertyName == nameof(IStatePersistanceService.IsEventDetailsVisible))
        {
            RefreshBackButtonVisibility();
        }
    }

    /// <summary>
    /// One shell applies every state change. Separate mode windows apply a title, back button, or
    /// taskbar change only when it belongs to the mode on this window.
    /// </summary>
    private bool AcceptsGlobalShellState()
    {
        if (!ShellPreferences.IsSeparateModeWindowsEnabled)
            return true;

        var mode = StatePersistanceService.ApplicationMode;
        if (mode == WinoApplicationMode.Settings)
            return DisplayedMode == WinoApplicationMode.Settings;

        return mode == HomeMode;
    }

    private void RefreshBackButtonVisibility()
    {
        if (!_isBackButtonVisibilityReady || _isAppLocked)
        {
            ShellTitleBar.IsBackButtonVisible = false;
            return;
        }

        ShellTitleBar.IsBackButtonVisible = NavigationService.CanGoBack()
            || (ShellPreferences.IsSeparateModeWindowsEnabled && DisplayedMode == WinoApplicationMode.Settings);
    }

    private ITitleBarSearchHost? ResolveActiveTitleBarSearchHost()
    {
        if (MainShellFrame.Content is WinoAppShell shellPage)
        {
            return shellPage.GetFrame(NavigationReferenceFrame.InnerShellFrame)?.Content as ITitleBarSearchHost;
        }

        return MainShellFrame.Content as ITitleBarSearchHost;
    }

    private void OnTitleBarSearchTextReplaced(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(() => SynchronizeTitleBarSearchBox());

    private void SynchronizeTitleBarSearchBox(bool resetReach = false)
    {
        _isSynchronizingTitleBarSearch = true;
        try
        {
            TitleBarSearchBox.IsEnabled = _activeTitleBarSearchHost != null;
            TitleBarSearchBox.Mode = _activeTitleBarSearchHost?.SearchMode ?? SearchBarMode.Mail;
            TitleBarSearchBox.PlaceholderText = Translator.SearchBarPlaceholder;
            TitleBarSearchBox.ItemsSource = _activeTitleBarSearchHost?.SearchSuggestions;
            TitleBarSearchBox.Text = _activeTitleBarSearchHost?.SearchText ?? string.Empty;
            TitleBarSearchBox.SearchHistoryItemsSource = _activeTitleBarSearchHost is null
                ? null
                : SearchHistoryService.GetHistory(_activeTitleBarSearchHost.SearchMode);
            if (resetReach && _activeTitleBarSearchHost is IMailTitleBarSearchHost)
                TitleBarSearchBox.SearchReach = SearchBarReach.DownloadedOnly;
        }
        finally
        {
            _isSynchronizingTitleBarSearch = false;
        }
    }

    private async void TitleBarSearchTextChanged(object? sender, SearchBarTextChangedEventArgs args)
    {
        if (_isSynchronizingTitleBarSearch || _activeTitleBarSearchHost == null)
            return;

        _activeTitleBarSearchHost.SearchText = args.Text;
        await _activeTitleBarSearchHost.OnTitleBarSearchTextChangedAsync();
    }

    private void TitleBarClearSearchHistoryRequested(object? sender, EventArgs e)
    {
        if (_activeTitleBarSearchHost == null)
            return;

        SearchHistoryService.Clear(_activeTitleBarSearchHost.SearchMode);
        TitleBarSearchBox.SearchHistoryItemsSource = [];
    }

    [DynamicWindowsRuntimeCast(typeof(Control))]
    private void TitleBarSearchDismissed(object? sender, EventArgs args)
    {
        if (_activeTitleBarSearchHost is BasePage page)
        {
            if (FocusManager.FindFirstFocusableElement(page) is Control first)
                first.Focus(FocusState.Programmatic);
            else
                page.Focus(FocusState.Programmatic);
        }
    }

    private async void TitleBarSearchSubmitted(object? sender, SearchBarSubmittedEventArgs args)
    {
        if (_activeTitleBarSearchHost == null)
            return;

        SearchHistoryService.Record(args.Mode, args.QueryText);
        if (_activeTitleBarSearchHost is IMailTitleBarSearchHost mailHost)
            await mailHost.OnMailSearchSubmittedAsync(args);
        else
        {
            var suggestion = args.ChosenSuggestion as TitleBarSearchSuggestion;
            if (suggestion is not null)
                _activeTitleBarSearchHost.OnTitleBarSearchSuggestionChosen(suggestion);
            await _activeTitleBarSearchHost.OnTitleBarSearchSubmittedAsync(args.QueryText, suggestion);
        }

        SynchronizeTitleBarSearchBox();
    }

    private async void OnAppWindowClosing(object sender, AppWindowClosingEventArgs e)
    {
        var app = Application.Current as App;

        if (_allowClose || app?.IsExiting == true)
            return;

        // Another mode window is still open. Close only this one.
        if (OtherShellWindowsExist())
        {
            e.Cancel = true;

            if (_isCloseRequestInProgress)
                return;

            _isCloseRequestInProgress = true;

            try
            {
                if (!await PrepareMailModeForCloseAsync())
                    return;

                _suppressSessionLock = true;
                PrepareForClose();
                Close();
            }
            finally
            {
                _isCloseRequestInProgress = false;
            }

            return;
        }

        // Snapshot the preference once so a single close request cannot take different branches
        // before and after asynchronous draft/compose confirmation.
        var closeBehavior = PreferencesService.AppCloseBehavior;

        if (app?.TryExitApplicationOnShellWindowClose(closeBehavior) == true)
            return;

        e.Cancel = true;

        if (_isCloseRequestInProgress)
            return;

        _isCloseRequestInProgress = true;

        try
        {
            if (!await PrepareMailModeForCloseAsync())
                return;

            if (app?.TryPrepareForBackgroundShellWindowClose(closeBehavior) != true)
                return;

            PrepareForClose();

            // PrepareForClose removes this handler and permits the real close. The managed
            // app and tray keep running, but this HWND and its complete XAML tree do not.
            Close();
        }
        finally
        {
            _isCloseRequestInProgress = false;
        }
    }

    private void PreferencesServiceChanged(object? sender, string propertyName)
    {
        if (propertyName != nameof(IPreferencesService.IsWinoAccountButtonHidden))
            return;

        if (DispatcherQueue.HasThreadAccess)
        {
            UpdateWinoAccountButtonVisibility();
            return;
        }

        DispatcherQueue.TryEnqueue(UpdateWinoAccountButtonVisibility);
    }

    private void UpdateShellTitles()
    {
        // The TitleBar's own Title/Subtitle stay unset. Rendering them ourselves is what
        // lets a running synchronization fade them without collapsing their columns.
        if (_isAppLocked)
        {
            // The stored mode title belongs to the previous session; the lock page shows the app's own name.
            var lockedTitle = Wino.NotificationHost.Contracts.ReleaseIdentity.Current.MailDisplayName;
            ShellTitleText.Text = lockedTitle;
            ShellSubtitleText.Text = string.Empty;
            Title = lockedTitle;
            return;
        }

        _cachedModeTitle = StatePersistanceService.AppModeTitle;
        _cachedSubtitle = StatePersistanceService.CoreWindowTitle;
        ShellTitleText.Text = _cachedModeTitle;
        ShellSubtitleText.Text = _cachedSubtitle;
        Title = string.IsNullOrWhiteSpace(_cachedSubtitle)
            ? _cachedModeTitle
            : $"{_cachedModeTitle} - {_cachedSubtitle}";
    }

    private void ShellSettingsButtonClicked(object sender, RoutedEventArgs e)
    {
        if (_isAppLocked || DisplayedMode == WinoApplicationMode.Settings)
            return;

        NavigationService.ChangeApplicationMode(WinoApplicationMode.Settings);
    }

    private void UpdateSeparateModeChrome()
    {
        if (_isPreparedForClose)
            return;

        ShellSettingsButton.Visibility = ShellPreferences.IsSeparateModeWindowsEnabled
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateWinoAccountButtonVisibility()
        => WinoAccountButton.Visibility = PreferencesService.IsWinoAccountButtonHidden
            ? Visibility.Collapsed
            : Visibility.Visible;

    public void PrepareForClose()
    {
        if (_isPreparedForClose)
            return;

        _isPreparedForClose = true;
        _allowClose = true;

        AppWindow.Closing -= OnAppWindowClosing;
        StatePersistanceService.StatePropertyChanged -= StatePersistenceServiceChanged;
        PreferencesService.PreferenceChanged -= PreferencesServiceChanged;
        AppLockService.StateChanged -= AppLockServiceStateChanged;
        UnregisterRecipients();

        // Requests waiting for the unlock end with this window; their callers stay suspended and are collected.
        _pendingUnlockContinuation = null;
        _pendingUnlockCompletion = null;

        if (Content is UIElement rootElement)
        {
            rootElement.RemoveHandler(UIElement.PointerPressedEvent, _pointerPressedHandler);
        }

        DetachTitleBarSearchHost();
        DetachShellSynchronizationProvider();
        CloseHostedPopoutWindows();

        if (MainShellFrame.Content is WinoAppShell shellPage)
        {
            shellPage.PrepareForWindowClose();
        }

        Bindings.StopTracking();

        var rootContent = Content;
        WindowCleanupHelper.CleanupObject(rootContent);
        Content = null;
    }

    private void DetachTitleBarSearchHost()
    {
        ClearPageSearchBindings();
        _activeTitleBarSearchHost = null;
        TitleBarSearchBox.ItemsSource = null;
        TitleBarSearchBox.SearchHistoryItemsSource = null;
    }

    #region Title bar synchronization

    /// <summary>
    /// Rebinds the title bar's synchronization button to whichever mode is publishing a
    /// menu. The window never learns what any mode synchronizes; it only forwards the
    /// surface <see cref="IShellMenuProvider"/> exposes.
    /// </summary>
    private void ApplyShellSynchronizationProvider()
    {
        var provider = ResolveActiveShellMenuProvider();

        if (!ReferenceEquals(_activeSynchronizationProvider, provider))
        {
            if (_activeSynchronizationProvider != null)
            {
                _activeSynchronizationProvider.PropertyChanged -= ShellSynchronizationProviderPropertyChanged;
            }

            _activeSynchronizationProvider = provider;

            if (_activeSynchronizationProvider != null)
            {
                _activeSynchronizationProvider.PropertyChanged += ShellSynchronizationProviderPropertyChanged;
            }
        }

        RefreshShellSynchronizationButton();
    }

    private IShellMenuProvider? ResolveActiveShellMenuProvider()
        => MainShellFrame.Content is WinoAppShell shellPage ? shellPage.CurrentShellMenuProvider : null;

    private void ShellSynchronizationProviderPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (!ReferenceEquals(sender, _activeSynchronizationProvider))
            return;

        if (e.PropertyName is not (nameof(IShellMenuProvider.IsSynchronizationSupported)
            or nameof(IShellMenuProvider.CanSynchronize)
            or nameof(IShellMenuProvider.SynchronizationState)
            or nameof(IShellMenuProvider.SynchronizationDescription)
            or nameof(IShellMenuProvider.SynchronizationToolTip)))
        {
            return;
        }

        DispatcherQueue.TryEnqueue(RefreshShellSynchronizationButton);
    }

    /// <summary>
    /// The provider computes its state from the synchronization manager on every read, so
    /// progress updates only have to nudge the button rather than carry a payload.
    /// </summary>
    public void Receive(AccountSynchronizationProgressUpdatedMessage message)
        => DispatcherQueue.TryEnqueue(RefreshShellSynchronizationButton);

    private void RefreshShellSynchronizationButton()
    {
        var provider = _activeSynchronizationProvider;

        if (provider?.IsSynchronizationSupported != true)
        {
            ShellSynchronizationButton.Visibility = Visibility.Collapsed;
            ShellSynchronizationButton.IsSynchronizing = false;
            SetShellTitleReservesSynchronizationButton(false);

            // Switching to a mode without synchronization while the pill was out must not
            // leave the title faded behind it.
            SetShellTitleFaded(false);

            return;
        }

        var state = provider.SynchronizationState;

        ShellSynchronizationButton.Visibility = Visibility.Visible;
        SetShellTitleReservesSynchronizationButton(true);
        ShellSynchronizationButton.IsSynchronizing = state.IsSynchronizing;
        ShellSynchronizationButton.IsIndeterminate = state.IsIndeterminate;
        ShellSynchronizationButton.Progress = state.ProgressPercentage;
        ShellSynchronizationButton.Description = provider.SynchronizationDescription ?? string.Empty;
        ShellSynchronizationButton.IdleToolTip = provider.SynchronizationToolTip ?? string.Empty;

        // A running synchronization leaves the button looking enabled - the click handler
        // is what refuses to restart it - because the disabled visual state dims the glyph,
        // and dimming it would wash out the pill the state is being reported in.
        // CanSynchronize and the state are read separately from a manager that changes on other
        // threads, so they can briefly disagree as a synchronization starts or ends. Disabling
        // the focused button would send keyboard focus on to the search box, so it stays enabled.
        ShellSynchronizationButton.IsEnabled = provider.CanSynchronize
            || state.IsSynchronizing
            || ShellSynchronizationButton.FocusState != FocusState.Unfocused;

        // The expanded pill overhangs the title, so the title steps aside while it is out.
        SetShellTitleFaded(state.IsSynchronizing);

        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ShellSynchronizationButton,
            state.IsSynchronizing
                ? provider.SynchronizationDescription ?? string.Empty
                : provider.SynchronizationToolTip ?? string.Empty);
    }

    private async void ShellSynchronizationButtonClicked(object sender, RoutedEventArgs e)
    {
        var provider = _activeSynchronizationProvider;

        if (provider?.IsSynchronizationSupported != true || !provider.CanSynchronize)
            return;

        try
        {
            await provider.SynchronizeAsync();
        }
        catch (Exception exception)
        {
            // Failures are reported by the synchronizers through the shell info bar. The
            // button only has to stop claiming that something is running.
            Serilog.Log.Error(exception, "Title bar synchronization request failed.");
        }
        finally
        {
            RefreshShellSynchronizationButton();
        }
    }

    /// <summary>
    /// The title sits after the synchronization button's 36px footprint (plus its -2 overhang
    /// and spacing), so modes without synchronization, such as Settings, pull it back to the edge.
    /// Moving the title shifts the search box, and the TitleBar only recomputes its passthrough
    /// rects on resize, so they are refreshed here after the new layout is in place.
    /// </summary>
    private void SetShellTitleReservesSynchronizationButton(bool reserve)
    {
        var margin = new Thickness(reserve ? ShellTitleSynchronizationButtonInset : 0, 0, 0, 0);

        if (ShellTitleHost.Margin == margin)
            return;

        ShellTitleHost.Margin = margin;
        // ShellTitleBar.UpdateLayout();
        ShellTitleBar.RecomputeDragRegions();
    }

    /// <summary>
    /// Fades the title and subtitle while the synchronization pill is expanded over them.
    /// Opacity, not visibility: their layout has to stay put or the search box slides out of
    /// the middle of the window.
    /// </summary>
    private void SetShellTitleFaded(bool isFaded)
    {
        var targetOpacity = isFaded ? 0f : 1f;

        if (_shellTitleOpacity is not null && Math.Abs(_shellTitleOpacity.Value - targetOpacity) < 0.001f)
            return;

        _shellTitleOpacity = targetOpacity;

        var visual = ElementCompositionPreview.GetElementVisual(ShellTitleHost);
        var compositor = visual.Compositor;

        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1f, targetOpacity);
        animation.Duration = TimeSpan.FromMilliseconds(isFaded ? 140 : 220);

        // Coming back has to wait for the pill to finish collapsing over it.
        if (!isFaded)
        {
            animation.DelayTime = TimeSpan.FromMilliseconds(90);
        }

        visual.StartAnimation("Opacity", animation);
    }

    private void DetachShellSynchronizationProvider()
    {
        if (_activeSynchronizationProvider != null)
        {
            _activeSynchronizationProvider.PropertyChanged -= ShellSynchronizationProviderPropertyChanged;
            _activeSynchronizationProvider = null;
        }
    }

    #endregion

    private void CloseHostedPopoutWindows()
    {
        // A popped-out message belongs to Mail. Closing Calendar must not take it with it.
        if (ShellPreferences.IsSeparateModeWindowsEnabled && HomeMode != WinoApplicationMode.Mail && OtherShellWindowsExist())
            return;

        var windowManager = WinoApplication.Current.Services.GetService<IWinoWindowManager>();
        var hostedPopouts = windowManager?.GetWindows().OfType<HostedContentPopoutWindow>().ToList() ?? [];

        foreach (var hostedPopout in hostedPopouts)
        {
            hostedPopout.Close();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs e)
    {
        // The lock session ends with the last shell window, also when it closes to the tray. Closing
        // one mode window leaves the others unlocked.
        if (!_suppressSessionLock && !OtherShellWindowsExist())
            AppLockService.LockSession();

        Closed -= OnWindowClosed;
        AppWindow.Closing -= OnAppWindowClosing;
        if (RelayHealth is not null)
            RelayHealth.Changed -= RelayHealthChanged;

        // No need to prepare for close or cleanup if the application is exiting, as the process will be terminated shortly after.
        if ((Application.Current as App)?.IsExiting == true)
            return;

        PrepareForClose();
    }

    private async Task<bool> PrepareMailModeForCloseAsync()
    {
        if (MainShellFrame.Content is not WinoAppShell shellPage)
            return true;

        if (shellPage.GetFrame(NavigationReferenceFrame.InnerShellFrame)?.Content is not MailListPage mailListPage)
            return true;

        await mailListPage.ClearMailSelectionAsync();
        WeakReferenceMessenger.Default.Send(new DisposeRenderingFrameRequested());

        return true;
    }

    private void RegisterRecipients()
    {
        WeakReferenceMessenger.Default.Register<TitleBarShellContentUpdated>(this);
        WeakReferenceMessenger.Default.Register<ApplicationThemeChanged>(this);
        WeakReferenceMessenger.Default.Register<InfoBarMessageRequested>(this);
        WeakReferenceMessenger.Default.Register<InfoBarCloseRequested>(this);
        WeakReferenceMessenger.Default.Register<WinoAccountProfileUpdatedMessage>(this);
        WeakReferenceMessenger.Default.Register<WinoAccountProfileDeletedMessage>(this);
        WeakReferenceMessenger.Default.Register<DailyBriefingStateChanged>(this);
        WeakReferenceMessenger.Default.Register<DailyBriefingOpenRequested>(this);
        WeakReferenceMessenger.Default.Register<IntelligenceMetadataChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceAccessChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceEntitlementChanged>(this);
        WeakReferenceMessenger.Default.Register<WhatsNewOpened>(this);
        WeakReferenceMessenger.Default.Register<WhatsNewOpenRequested>(this);
        WeakReferenceMessenger.Default.Register<AccountSynchronizationProgressUpdatedMessage>(this);
        WeakReferenceMessenger.Default.Register<LanguageChanged>(this);
    }

    private void UnregisterRecipients()
    {
        WeakReferenceMessenger.Default.Unregister<TitleBarShellContentUpdated>(this);
        WeakReferenceMessenger.Default.Unregister<ApplicationThemeChanged>(this);
        WeakReferenceMessenger.Default.Unregister<InfoBarMessageRequested>(this);
        WeakReferenceMessenger.Default.Unregister<InfoBarCloseRequested>(this);
        WeakReferenceMessenger.Default.Unregister<WinoAccountProfileUpdatedMessage>(this);
        WeakReferenceMessenger.Default.Unregister<WinoAccountProfileDeletedMessage>(this);
        WeakReferenceMessenger.Default.Unregister<DailyBriefingStateChanged>(this);
        WeakReferenceMessenger.Default.Unregister<DailyBriefingOpenRequested>(this);
        WeakReferenceMessenger.Default.Unregister<IntelligenceMetadataChanged>(this);
        WeakReferenceMessenger.Default.Unregister<WinoIntelligenceAccessChanged>(this);
        WeakReferenceMessenger.Default.Unregister<WinoIntelligenceEntitlementChanged>(this);
        WeakReferenceMessenger.Default.Unregister<WhatsNewOpened>(this);
        WeakReferenceMessenger.Default.Unregister<WhatsNewOpenRequested>(this);
        WeakReferenceMessenger.Default.Unregister<AccountSynchronizationProgressUpdatedMessage>(this);
        WeakReferenceMessenger.Default.Unregister<LanguageChanged>(this);
    }

    private const int InfoBarDismissSeconds = 5;
    private const int InfoBarWithActionDismissSeconds = 10;

    private readonly Queue<InfoBarMessageRequested> _pendingInfoBarMessages = new();

    // Sending closes the composer, which can open the next message by itself; that is not the user's next navigation.
    private static readonly TimeSpan InfoBarCloseGrace = TimeSpan.FromSeconds(2);
    private InfoBarMessageRequested? _shownInfoBarMessage;
    private DateTime _shownInfoBarMessageAt;

    private void CloseInfoBarMessage(string closeKey)
    {
        if (string.IsNullOrEmpty(closeKey))
            return;

        if (_pendingInfoBarMessages.Any(pending => pending.CloseKey == closeKey))
        {
            var kept = _pendingInfoBarMessages.Where(pending => pending.CloseKey != closeKey).ToList();
            _pendingInfoBarMessages.Clear();
            foreach (var pending in kept)
                _pendingInfoBarMessages.Enqueue(pending);
        }

        if (ShellInfoBar.IsOpen && _shownInfoBarMessage?.CloseKey == closeKey && DateTime.UtcNow - _shownInfoBarMessageAt >= InfoBarCloseGrace)
            ShellInfoBar.IsOpen = false;
    }

    /// <summary>A message with a close key stays until its owner closes it (next navigation or send) or the user does.</summary>
    private static bool IsKeptUntilClosed(InfoBarMessageRequested? message) => !string.IsNullOrEmpty(message?.CloseKey);

    private void ShellInfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (!_isAppLocked && _pendingInfoBarMessages.TryDequeue(out var message))
            ShowInfoBarMessage(message);
    }

    private void ShowInfoBarMessage(InfoBarMessageRequested message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            // Messages can name accounts, folders or senders, so they wait for the unlock.
            if (_isAppLocked)
            {
                _pendingInfoBarMessages.Enqueue(message);
                return;
            }

            if (ShellInfoBar.IsOpen)
            {
                _pendingInfoBarMessages.Enqueue(message);

                // A kept offer must not hold back every later message: it steps aside and comes back after them.
                if (IsKeptUntilClosed(_shownInfoBarMessage) && _shownInfoBarMessage is { } kept)
                {
                    _pendingInfoBarMessages.Enqueue(kept);
                    ShellInfoBar.IsOpen = false;
                }

                return;
            }

            var isKept = IsKeptUntilClosed(message);
            ShellInfoBar.IsClosable = isKept;

            if (string.IsNullOrEmpty(message.ActionButtonTitle) || message.Action == null)
            {
                ShellInfoBar.ActionButton = null;
                ShellInfoBar.DismissInterval = isKept ? 0 : InfoBarDismissSeconds;
            }
            else
            {
                var actionButton = new Button()
                {
                    Content = message.ActionButtonTitle,
                    // The button usually navigates; the bar must not stay over the page it opens.
                    Command = new RelayCommand(() =>
                    {
                        ShellInfoBar.IsOpen = false;
                        message.Action();
                    })
                };
                AutomationProperties.SetAutomationId(actionButton, "ShellInfoBarActionButton");
                AutomationProperties.SetName(actionButton, message.ActionButtonTitle);
                ShellInfoBar.ActionButton = actionButton;

                // A bar with a button stays long enough to reach the button, as on iOS.
                ShellInfoBar.DismissInterval = isKept ? 0 : InfoBarWithActionDismissSeconds;
            }

            AutomationProperties.SetName(ShellInfoBar, string.IsNullOrEmpty(message.Title) ? message.Message : message.Title);

            ShellInfoBar.Message = message.Message;
            ShellInfoBar.Title = message.Title;
            ShellInfoBar.Severity = message.Severity.AsMUXCInfoBarSeverity();
            _shownInfoBarMessage = message;
            _shownInfoBarMessageAt = DateTime.UtcNow;
            ShellInfoBar.IsOpen = true;
        });
    }

    private int _accountPresentationVersion;

    private void UpdateWinoAccountState(WinoAccount? account)
    {
        var isSignedIn = account != null;

        WinoAccountSignedOutView.Visibility = isSignedIn ? Visibility.Collapsed : Visibility.Visible;
        WinoAccountSignedInView.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;

        WinoAccountButtonPicture.Visibility = isSignedIn ? Visibility.Visible : Visibility.Collapsed;
        WinoAccountSignedOutIcon.Visibility = isSignedIn ? Visibility.Collapsed : Visibility.Visible;

        var displayName = string.IsNullOrWhiteSpace(account?.DisplayName) ? account?.Email : account.DisplayName;
        var initials = GetInitials(displayName);

        WinoAccountButtonPicture.Initials = initials;
        WinoAccountFlyoutPicture.Initials = initials;
        WinoAccountButtonPicture.DisplayName = displayName ?? Translator.WinoAccount_Titlebar_SignedOutTitle;
        WinoAccountFlyoutPicture.DisplayName = displayName ?? Translator.WinoAccount_Titlebar_SignedOutTitle;

        WinoAccountFlyoutNameText.Text = displayName ?? string.Empty;
        WinoAccountFlyoutEmailText.Text = account?.Email ?? string.Empty;
        WinoAccountButtonPicture.ProfilePicture = null;
        WinoAccountFlyoutPicture.ProfilePicture = null;
        var version = ++_accountPresentationVersion;
        if (account is not null) _ = LoadWinoAccountAvatarAsync(account, version);
    }

    private async Task LoadWinoAccountAvatarAsync(WinoAccount account, int version)
    {
        var path = await WinoAccountProfileService.GetAvatarPathAsync(account.Id, account.AvatarRevision);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (version != _accountPresentationVersion) return;
            var image = Wino.Mail.WinUI.Helpers.XamlHelpers.AccountAvatarToBitmapImage(path);
            WinoAccountButtonPicture.ProfilePicture = image;
            WinoAccountFlyoutPicture.ProfilePicture = image;
        });
    }

    private async void WinoAccountFlyoutOpened(object sender, object args)
    {
        try
        {
            await WinoAccountProfileService.RefreshProfileAsync();
            var account = await WinoAccountProfileService.GetActiveAccountAsync();
            UpdateWinoAccountState(account);
        }
        catch (Exception exception)
        {
            WinoApplication.Current.Services.GetRequiredService<IWinoLogger>().CaptureException(exception, nameof(WinoAccountFlyoutOpened));
        }
    }

    private static string GetInitials(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return "W";
        }

        var localPart = email.Split('@')[0];
        var segments = localPart
            .Split(['.', '_', '-', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Where(segment => !string.IsNullOrWhiteSpace(segment))
            .Take(2)
            .ToArray();

        if (segments.Length == 0)
        {
            return email[..1].ToUpperInvariant();
        }

        return string.Concat(segments.Select(segment => char.ToUpperInvariant(segment[0])));
    }

    private async void RegisterWinoAccountClicked(object sender, RoutedEventArgs e)
    {
        WinoAccountFlyout.Hide();
        var account = await MailDialogService.ShowWinoAccountRegistrationDialogAsync();
        if (account != null)
        {
            ShowInfoBarMessage(new InfoBarMessageRequested(
                InfoBarMessageType.Success,
                Translator.GeneralTitle_Info,
                string.Format(Translator.WinoAccount_RegisterSuccessMessage, account.Email)));
        }
    }

    private async void LoginWinoAccountClicked(object sender, RoutedEventArgs e)
    {
        WinoAccountFlyout.Hide();
        var account = await MailDialogService.ShowWinoAccountLoginDialogAsync();
        if (account != null)
        {
            ShowInfoBarMessage(new InfoBarMessageRequested(
                InfoBarMessageType.Success,
                Translator.GeneralTitle_Info,
                string.Format(Translator.WinoAccount_LoginSuccessMessage, account.Email)));
        }
    }

    private void ManageWinoAccountClicked(object sender, RoutedEventArgs e)
    {
        WinoAccountFlyout.Hide();

        // Navigate switches the shell into Settings mode when the target is a settings-only page.
        NavigationService.Navigate(WinoPage.WinoAccountManagementPage);
    }

    private async void SignOutWinoAccountClicked(object sender, RoutedEventArgs e)
    {
        var activeAccount = await WinoAccountProfileService.GetActiveAccountAsync();
        if (activeAccount == null)
        {
            ShowInfoBarMessage(new InfoBarMessageRequested(
                InfoBarMessageType.Warning,
                Translator.GeneralTitle_Info,
                Translator.WinoAccount_SignOut_NoAccountMessage));
            return;
        }

        await WinoAccountProfileService.SignOutAsync();

        ShowInfoBarMessage(new InfoBarMessageRequested(
            InfoBarMessageType.Success,
            Translator.GeneralTitle_Info,
            string.Format(Translator.WinoAccount_SignOut_SuccessMessage, activeAccount.Email)));
    }

}
