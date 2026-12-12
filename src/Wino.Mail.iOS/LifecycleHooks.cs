using BackgroundTasks;
using CommunityToolkit.Mvvm.Messaging;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels.Lifecycle;
using Wino.Platform.Apple.Services;

namespace Wino.Mail.iOS;

/// <summary>
/// Notification categories, the response delegate's services, calendar reminders, snooze wake notifications and the badge (Mac
/// AppDelegate.Notifications). The delegate itself is installed before launching finishes so a cold-launch tap is kept.
/// </summary>
internal sealed class NotificationsLifecycleHook(IServiceProvider services, AppleNotificationResponseHandler responses)
    : IApplicationLifecycleHook, IRecipient<AccountCreatedMessage>
{
    public async Task ServicesReadyAsync()
    {
        var builder = services.GetRequiredService<INotificationBuilder>();
        // Categories exist before any request so actions show on the first notification.
        (builder as AppleNotificationBuilder)?.RegisterCategories();
        responses.Attach(services);
        await services.GetRequiredService<ICalendarReminderServer>().StartAsync();
        // Snooze wake times go to the notification center ahead of time, so they fire while the app is suspended or closed.
        _ = services.GetRequiredService<AppleMailSnoozeScheduler>().StartAsync();
        await builder.UpdateTaskbarIconBadgeAsync();
        // The relay alert's Notification Service Extension needs to know the accounts behind the relay's cid values.
        await services.GetRequiredService<Wino.Platform.iOS.PushRelay.RelayExtensionAccountDirectory>().StartAsync();
        // Contact pictures go to the App Group so the extension can attach the same avatar the app would.
        _ = services.GetRequiredService<Wino.Platform.iOS.PushRelay.RelayExtensionPictureMirror>().StartAsync();
        services.GetRequiredService<IMessenger>().Register<AccountCreatedMessage>(this);
        _ = RequestAuthorizationWhenAccountExistsAsync();
    }

    public void Receive(AccountCreatedMessage message) => _ = RequestAuthorizationAsync();

    // iOS shows its permission prompt only when asked, and a fresh install has no reason to ask before the first notification.
    private async Task RequestAuthorizationWhenAccountExistsAsync()
    {
        try
        {
            var accounts = await services.GetRequiredService<IAccountService>().GetAccountsAsync();
            if (accounts is { Count: > 0 }) await RequestAuthorizationAsync();
        }
        catch (Exception error) { Serilog.Log.Warning(error, "Reading the accounts for the notification permission failed."); }
    }

    private async Task RequestAuthorizationAsync()
    {
#if DEBUG
        // Headless Simulator runs cannot answer the system prompt; this marker file keeps it away.
        if (File.Exists(Path.Combine(Path.GetTempPath(), "wino-debug", "no-notification-prompt"))) return;
#endif
        try
        {
            if (services.GetRequiredService<INotificationBuilder>() is AppleNotificationBuilder builder)
                await builder.EnsureAuthorizationAsync();
        }
        catch (Exception error) { Serilog.Log.Warning(error, "The notification permission could not be requested."); }
    }

    public async Task StoppingAsync(bool runtimeStarted)
    {
        responses.Detach();
        if (runtimeStarted) await services.GetRequiredService<ICalendarReminderServer>().StopAsync();
    }
}

/// <summary>Routes the URLs and files that arrived while the app was launching.</summary>
internal sealed class ActivationLifecycleHook(IServiceProvider services) : IApplicationLifecycleHook
{
    public Task ServicesReadyAsync() => services.GetRequiredService<UIKitActivationCoordinator>().SetReady();

    public Task StoppingAsync(bool runtimeStarted) => Task.CompletedTask;
}

/// <summary>Runs the Home Screen quick action that launched the app and keeps the published set current.</summary>
internal sealed class QuickActionsLifecycleHook(IServiceProvider services) : IApplicationLifecycleHook
{
    public async Task ServicesReadyAsync()
    {
        var items = services.GetRequiredService<UIKitQuickActionItems>();
        items.Start();
#if DEBUG
        items.RegisterDebugCommands(services.GetRequiredService<UIKitQuickActionCoordinator>());
#endif
        await services.GetRequiredService<UIKitQuickActionCoordinator>().SetReady();
    }

    public Task StoppingAsync(bool runtimeStarted)
    {
        services.GetRequiredService<UIKitQuickActionItems>().Stop();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Background refresh: BGTaskScheduler wakes the app and the shared runtime runs one bounded synchronization
/// (<see cref="IApplicationRuntime.SynchronizeOnceAsync"/>). The handlers are registered before launching finishes
/// (<see cref="Register"/>); requests are submitted once services are ready and whenever the scene goes to the background.
/// </summary>
internal sealed class BackgroundRefreshLifecycleHook(IServiceProvider services) : IApplicationLifecycleHook
{
    public const string RefreshTaskId = "com.winomail.macos.refresh";
    public const string ProcessingTaskId = "com.winomail.macos.processing";
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(15);
    private static Func<IApplicationRuntime?>? _runtime;
    private static Func<IPushRelayRegistrationService?>? _pushRelay;
    private static Func<UIKitQuickActionItems?>? _quickActions;

    public Task ServicesReadyAsync()
    {
        _runtime = () => services.GetService<IApplicationRuntime>();
        _pushRelay = () => services.GetService<IPushRelayRegistrationService>();
        _quickActions = () => services.GetService<UIKitQuickActionItems>();
        Schedule();
        return Task.CompletedTask;
    }

    public Task StoppingAsync(bool runtimeStarted)
    {
        _runtime = null;
        _pushRelay = null;
        _quickActions = null;
        return Task.CompletedTask;
    }

    /// <summary>Registers the task handlers. Must run before application:didFinishLaunchingWithOptions: returns.</summary>
    public static void Register()
    {
        BGTaskScheduler.Shared.Register(RefreshTaskId, null, task => Run(task, reschedule: true));
        BGTaskScheduler.Shared.Register(ProcessingTaskId, null, task => Run(task, reschedule: false));
    }

    /// <summary>Asks for the next refresh; the system decides when it runs.</summary>
    public static void Schedule()
    {
        var request = new BGAppRefreshTaskRequest(RefreshTaskId) { EarliestBeginDate = (NSDate)DateTime.UtcNow.Add(RefreshInterval) };
        if (OperatingSystem.IsIOSVersionAtLeast(27))
            BGTaskScheduler.Shared.Submit(request, error => NotScheduled(error));
        else if (!BGTaskScheduler.Shared.Submit(request, out var error))
            NotScheduled(error);
    }

    private static void NotScheduled(NSError? error)
    {
        if (error is not null) Serilog.Log.Information("Background refresh was not scheduled: {Error}", error.LocalizedDescription);
    }

    private static async void Run(BGTask task, bool reschedule)
    {
        if (reschedule) Schedule();
        using var cancellation = new CancellationTokenSource();
        task.ExpirationHandler = cancellation.Cancel;
        var success = false;
        try
        {
            if (_runtime?.Invoke() is { } runtime)
            {
                await runtime.SynchronizeOnceAsync(cancellation.Token);
                success = !cancellation.IsCancellationRequested;
            }
            // The only chance to move the next-meeting quick action on while the app stays in the background.
            if (!cancellation.IsCancellationRequested && _quickActions?.Invoke() is { } quickActions) await quickActions.RefreshAsync(cancellation.Token);
            // The daily relay check-in keeps the device alive on WinoRelay when no push woke the app for a while.
            if (!cancellation.IsCancellationRequested) await CheckInAsync(cancellation.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception exception) { Serilog.Log.Warning(exception, "Background synchronization failed."); }
        finally { task.SetTaskCompleted(success); }
    }

    /// <summary>
    /// Refreshes the relay registration when a scene returns to the foreground. Ignored until services are ready:
    /// sceneWillEnterForeground also fires during launch, before the database is open.
    /// </summary>
    public static void RequestForegroundRelaySync()
        => _pushRelay?.Invoke()?.RequestSync(PushRelaySyncReason.Foreground);

    /// <summary>Republishes the quick actions for the next long-press on the icon. Ignored until services are ready.</summary>
    public static void RequestQuickActionRefresh() => _quickActions?.Invoke()?.RequestRefresh();

    private static async Task CheckInAsync(CancellationToken cancellationToken)
    {
        if (_pushRelay?.Invoke() is not { } pushRelay) return;
        try { await pushRelay.CheckInAsync(cancellationToken); }
        catch (OperationCanceledException) { }
        catch (Exception exception) { Serilog.Log.Warning(exception, "Relay check-in during background refresh failed."); }
    }
}

/// <summary>
/// Wino Team and Wino Business in the shell (Windows ShellWindow over the shared <see cref="IOrganizationShellCoordinator"/>):
/// the first state read once services are ready, a refresh when the scene returns to the foreground, the coordinator's
/// one-minute tick only while the app is in the foreground, and the one-time notices through the shell banner. The
/// coordinator makes no request without a Wino Account, so a personal user pays for one idle timer only.
/// </summary>
internal sealed class OrganizationLifecycleHook(IServiceProvider services, IDispatcher dispatcher) : IApplicationLifecycleHook
{
    // A banner with an action closes itself after 10 seconds; banners share one place at the top of the window, so the
    // next notice waits for the previous one instead of covering it.
    private static readonly TimeSpan NoticeSpacing = TimeSpan.FromSeconds(10.5);

    private static OrganizationLifecycleHook? _current;
    private readonly Queue<OrganizationNotice> _notices = new();
    private IOrganizationShellCoordinator? _shell;
    private NSTimer? _timer;
    private bool _isShowingNotices;

    public async Task ServicesReadyAsync()
    {
        var shell = services.GetRequiredService<IOrganizationShellCoordinator>();
        if (!shell.IsEnabled) return;
        _shell = shell;
        shell.StateChanged += OnStateChanged;
        _current = this;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            if (global::UIKit.UIApplication.SharedApplication.ApplicationState != global::UIKit.UIApplicationState.Background) StartTimer();
        });
        _ = StartAsync(shell);
    }

    public Task StoppingAsync(bool runtimeStarted)
    {
        _current = null;
        if (_shell is { } shell) shell.StateChanged -= OnStateChanged;
        _shell = null;
        return dispatcher.ExecuteOnUIThread(StopTimer);
    }

    /// <summary>The scene came back to the foreground. Ignored until services are ready.</summary>
    public static void EnterForeground()
    {
        if (_current is not { _shell: { } shell } hook) return;
        shell.OnForeground();
        hook.StartTimer();
    }

    /// <summary>The scene left the foreground: the timer stops until it returns.</summary>
    public static void EnterBackground() => _current?.StopTimer();

    private static async Task StartAsync(IOrganizationShellCoordinator shell)
    {
        try { await shell.StartAsync(); }
        catch (Exception exception) { Serilog.Log.Warning(exception, "[Organization] The first organization state read failed."); }
    }

    private void StartTimer()
    {
        if (_timer is not null || _shell is not { } shell) return;
        _timer = NSTimer.CreateRepeatingScheduledTimer(shell.RefreshTimerInterval, _ => _shell?.OnRefreshTimerTick());
    }

    private void StopTimer()
    {
        _timer?.Invalidate();
        _timer = null;
    }

    private void OnStateChanged(object? sender, EventArgs e) => _ = ShowNoticesAsync();

    private async Task ShowNoticesAsync()
    {
        try
        {
            if (_shell is not { } shell) return;
            await Task.Delay(shell.NoticeDelay);
            await dispatcher.ExecuteOnUIThread(() =>
            {
                foreach (var notice in shell.TakeDueNotices()) _notices.Enqueue(notice);
            });
            if (_isShowingNotices) return;
            _isShowingNotices = true;
            try
            {
                var dialogs = services.GetRequiredService<IMailDialogService>();
                while (true)
                {
                    OrganizationNotice? next = null;
                    await dispatcher.ExecuteOnUIThread(() => next = _notices.Count > 0 ? _notices.Dequeue() : null);
                    if (next is not { } notice) break;
                    dialogs.InfoBarMessage(notice.Title, notice.Message, notice.Type, notice.ActionText, () => Open(notice));
                    await Task.Delay(NoticeSpacing);
                }
            }
            finally { _isShowingNotices = false; }
        }
        catch (Exception exception) { Serilog.Log.Warning(exception, "[Organization] Showing the organization notices failed."); }
    }

    private void Open(OrganizationNotice notice)
    {
        if (notice.Target is { } target)
            _ = services.GetRequiredService<IExternalLauncher>().LaunchUriAsync(target);
        else
            _ = services.GetRequiredService<UIKitNavigationService>().ShowSettingsPageAsync(WinoPage.SettingsPage, WinoPage.BusinessPage);
    }
}

#if WINO_APPSTORE
/// <summary>
/// App Store purchases (Mac AppDelegate.AppStore): listens for renewals and other transactions that arrive outside a
/// purchase, and links the purchases made for the signed-in Wino Account, retrying links that failed earlier. The sync
/// runs in the background so startup does not wait for StoreKit or the network.
/// </summary>
internal sealed class AppStoreLifecycleHook(IServiceProvider services) : IApplicationLifecycleHook
{
    public Task ServicesReadyAsync()
    {
        if (services.GetService<IWinoAppStorePurchaseService>() is not { IsAvailable: true } purchases) return Task.CompletedTask;
        purchases.StartTransactionUpdates();
        _ = SyncAsync(purchases);
        return Task.CompletedTask;
    }

    public Task StoppingAsync(bool runtimeStarted) => Task.CompletedTask;

    private static async Task SyncAsync(IWinoAppStorePurchaseService purchases)
    {
        try { await purchases.SyncOwnedPurchasesAsync(); }
        catch (Exception exception) { Serilog.Log.Warning(exception, "Syncing App Store purchases failed."); }
    }
}
#endif

#if DEBUG
/// <summary>Starts the file-command debug bridge (snapshots for remote development in the Simulator).</summary>
internal sealed class DebugBridgeLifecycleHook(IServiceProvider services, IDispatcher dispatcher) : IApplicationLifecycleHook
{
    public Task ServicesReadyAsync() => dispatcher.ExecuteOnUIThread(() => UIKitDebugBridge.Start(services));

    public Task StoppingAsync(bool runtimeStarted) => Task.CompletedTask;
}
#endif
