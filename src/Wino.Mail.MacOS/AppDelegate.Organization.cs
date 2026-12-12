using AppKit;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS;

/// <summary>
/// Wino Team and Wino Business in the Mac shell, over the shared <see cref="IOrganizationShellCoordinator"/> (the
/// Windows ShellWindow is the reference): the first read at start, a refresh when Wino becomes active, the one-minute
/// tick, the app lock prompt and setup cover an organization asks for, and its one-time notices in the main window's
/// info bar. The coordinator returns at once for a personal user, and no timer is created when organization features
/// are off.
/// </summary>
public sealed partial class AppDelegate
{
    private IOrganizationShellCoordinator? _organization;
    private NSTimer? _organizationTimer;
    private Task? _organizationPrompt;
    private bool _isOrganizationAppLockPromptShown;

    partial void OrganizationServicesReady()
    {
        if (_services is not { } services) return;
        var organization = services.GetRequiredService<IOrganizationShellCoordinator>();
        _organization = organization;
        if (!organization.IsEnabled) return;
        _ = _dispatcher.ExecuteOnUIThread(() =>
        {
            if (_terminating) return;
            organization.StateChanged += OrganizationStateChanged;
            _organizationTimer = NSTimer.CreateRepeatingTimer(organization.RefreshTimerInterval.TotalSeconds, _ => organization.OnRefreshTimerTick());
            NSRunLoop.Main.AddTimer(_organizationTimer, NSRunLoopMode.Common);
#if DEBUG
            RegisterOrganizationDebugCommands(services, organization);
#endif
        });
        Observe(organization.StartAsync());
    }

    private void OrganizationDidBecomeActive()
    {
        if (_runtimeStarted) _organization?.OnForeground();
    }

    /// <summary>Raised on the main thread once the managed preferences were applied.</summary>
    private void OrganizationStateChanged(object? sender, EventArgs args)
    {
        if (_terminating) return;
        _appLock?.OrganizationStateChanged();
        Observe(PromptThenShowOrganizationNoticesAsync());
    }

    // A notice shown under the app lock prompt would time out unseen, so it waits for the prompt to close.
    private async Task PromptThenShowOrganizationNoticesAsync()
    {
        _organizationPrompt = _organizationPrompt is { IsCompleted: false } running ? running : PromptForRequiredAppLockAsync();
        await _organizationPrompt;
        if (_organization is not { } organization) return;
        await Task.Delay(organization.NoticeDelay);
        if (_appLock is { } appLock) await await OnMainAsync(appLock.WhenUnlockedAsync);
        await _dispatcher.ExecuteOnUIThread(ShowOrganizationNotices);
    }

    private void ShowOrganizationNotices()
    {
        if (_terminating || _organization is not { } organization || IsAppLocked) return;
        foreach (var notice in organization.TakeDueNotices())
        {
            void Act()
            {
                if (notice.Target is { } target) Observe(_services!.GetRequiredService<IExternalLauncher>().LaunchUriAsync(target));
                else OpenBusinessSettings();
            }

            // The shell window's bar; without one (in the background, or the Welcome window too narrow) the dialog service's fallback.
            if (!InlineInfoBarPresenter.TryShow(_window, notice.Title, notice.Message, notice.Type, notice.ActionText, Act))
                _services?.GetRequiredService<IMailDialogService>().InfoBarMessage(notice.Title, notice.Message, notice.Type, notice.ActionText, Act);
        }
    }

    private void OpenBusinessSettings() => Navigate(navigation => navigation.Navigate(WinoPage.BusinessPage));

    /// <summary>
    /// An organization that requires the app lock asks once per window to set it up. It is not a hard block: the App
    /// lock page then refuses to turn the lock off ("Block until set" is the setup cover instead).
    /// </summary>
    private async Task PromptForRequiredAppLockAsync()
    {
        if (_isOrganizationAppLockPromptShown || _organization is not { ShouldPromptForAppLock: true } organization) return;
        _isOrganizationAppLockPromptShown = true;

        // At start the refresh can finish before the main window is on screen.
        for (var attempt = 0; attempt < 40 && !await OnMainAsync(() => _window is { IsVisible: true } && !IsAppLocked) && !_terminating; attempt++)
            await Task.Delay(250);

        var ready = await OnMainAsync(() => _window is { IsVisible: true } && !IsAppLocked && organization.ShouldPromptForAppLock);
        if (!ready || _terminating)
        {
            _isOrganizationAppLockPromptShown = false;
            return;
        }

        var confirmed = await _services!.GetRequiredService<IMailDialogService>().ShowConfirmationDialogAsync(
            string.Format(Translator.Business_AppLockRequiredMessage, organization.Current.OrganizationName),
            Translator.Business_AppLockRequiredTitle,
            Translator.Business_AppLockRequiredButton);
        if (confirmed) await _dispatcher.ExecuteOnUIThread(() => Navigate(navigation => navigation.Navigate(WinoPage.AppLockPage)));
    }

    private async Task<T> OnMainAsync<T>(Func<T> read)
    {
        T value = default!;
        await _dispatcher.ExecuteOnUIThread(() => value = read());
        return value;
    }

    partial void OrganizationStopping()
    {
        _organizationTimer?.Invalidate();
        _organizationTimer?.Dispose();
        _organizationTimer = null;
        if (_organization is { } organization) organization.StateChanged -= OrganizationStateChanged;
    }

#if DEBUG
    /// <summary>
    /// "org-state" prints what the app enforces (organization, plan, role, the app lock rules, managed settings);
    /// "org-refresh" forces a refresh; "org-notices" takes the due notices and shows them.
    /// </summary>
    private void RegisterOrganizationDebugCommands(IServiceProvider services, IOrganizationShellCoordinator organization)
    {
        var service = services.GetRequiredService<IWinoOrganizationService>();
        Views.Settings.BusinessDebug.Register(services);
        MacDebugBridge.Register("org-state", _ => Task.FromResult(DescribeOrganization(organization, service)));
        MacDebugBridge.Register("org-refresh", async _ =>
        {
            await service.RefreshAsync(force: true);
            await Task.Delay(500);
            return DescribeOrganization(organization, service);
        });
        // "notify-last" prints the newest delivered notification's body and category (the flagged-sender line, no reply).
        MacDebugBridge.Register("notify-last", _ =>
        {
            var delivered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            UserNotifications.UNUserNotificationCenter.Current.GetDeliveredNotifications(list =>
            {
                var last = list.OrderByDescending(item => (DateTime)item.Date).FirstOrDefault();
                delivered.TrySetResult(last is null ? "none" :
                    $"title='{last.Request.Content.Title}' body='{last.Request.Content.Body.Replace("\n", " / ")}' category={last.Request.Content.CategoryIdentifier}");
            });
            return delivered.Task;
        });
        // "notify-describe MAILID" prints the notification request a new mail would get (body, category).
        MacDebugBridge.Register("notify-describe", async args =>
            services.GetRequiredService<INotificationBuilder>() is Wino.Platform.Apple.Services.AppleNotificationBuilder builder && args.Length > 0
                ? await builder.DescribeMailRequestAsync(Guid.Parse(args[0]))
                : "usage: notify-describe MAILID");
        MacDebugBridge.Register("org-notices", async _ =>
        {
            await _dispatcher.ExecuteOnUIThread(ShowOrganizationNotices);
            return "ok";
        });
    }

    private static string DescribeOrganization(IOrganizationShellCoordinator organization, IWinoOrganizationService service)
    {
        var state = organization.Current;
        var managed = string.Join(", ", state.ManagedSettings().Where(setting => setting.IsOn).Select(setting => setting.Key));
        return $"enabled={organization.IsEnabled} account={state.WinoAccountId?.ToString("N")[..8] ?? "none"} org='{state.OrganizationName}' " +
            $"active={state.IsActive} title='{state.SettingsTitle}' requireLock={state.RequireAppLock} blockLock={state.IsAppLockBlocking} " +
            $"setupRequired={organization.IsAppLockSetupRequired} prompt={organization.ShouldPromptForAppLock} refreshed={service.LastRefreshedUtc:HH:mm:ss} " +
            $"joinable='{state.Joinable?.OrganizationName}' announcement='{state.Announcement?.Text}' managed=[{managed}]";
    }
#endif
}
