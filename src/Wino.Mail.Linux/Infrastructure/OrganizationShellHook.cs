using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.ViewModels.Lifecycle;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// The shell's part of a Wino Team or Wino Business organization (Windows ShellWindow over the shared
/// IOrganizationShellCoordinator): reads the state at start, refreshes on the coordinator's one-minute timer and when the
/// main window becomes active, asks once per session to set up a required app lock, then shows the due notices in the
/// main window's message bar. Nothing runs, and no timer exists, when the platform has no organization settings.
/// </summary>
internal sealed class OrganizationShellHook(IServiceProvider services, IDispatcher dispatcher) : IApplicationLifecycleHook
{
    private const int ShellWaitAttempts = 40;
    private static readonly TimeSpan ShellWaitStep = TimeSpan.FromMilliseconds(250);

    private IOrganizationShellCoordinator? _coordinator;
    private IDisposable? _activeSubscription;
    private uint _timer;
    private bool _stopped;
    private bool _isAppLockPromptShown;
    private Task? _promptTask;

    public Task ServicesReadyAsync()
    {
        if (services.GetService<IOrganizationShellCoordinator>() is not { IsEnabled: true } coordinator) return Task.CompletedTask;
        _coordinator = coordinator;
        coordinator.StateChanged += StateChanged;
        _ = dispatcher.ExecuteOnUIThread(() =>
        {
            if (_stopped) return;
            var interval = (uint)Math.Max(1, coordinator.RefreshTimerInterval.TotalSeconds);
            _timer = GLib.Functions.TimeoutAddSeconds(GLib.Constants.PRIORITY_DEFAULT_IDLE, interval, () =>
            {
                if (_stopped) return false;
                coordinator.OnRefreshTimerTick();
                return true;
            });
            if (services.GetService<GtkNavigationService>()?.MainWindow?.Window is { } window)
            {
                _activeSubscription = GtkSignals.OnNotify(window, "is-active", () =>
                {
                    if (!_stopped && window.IsActive) coordinator.OnForeground();
                });
            }
        });
        // Notices due while the app lock showed wait for the unlock.
        if (services.GetService<AppLockCoordinator>() is { } appLock) appLock.Unlocked += Unlocked;
        _ = StartAsync(coordinator);
        return Task.CompletedTask;
    }

    private void Unlocked()
    {
        if (!_stopped && _coordinator is not null) _ = PromptThenShowNoticesAsync();
    }

    public Task StoppingAsync(bool runtimeStarted)
    {
        _stopped = true;
        if (_coordinator is not null) _coordinator.StateChanged -= StateChanged;
        if (services.GetService<AppLockCoordinator>() is { } appLock) appLock.Unlocked -= Unlocked;
        return dispatcher.ExecuteOnUIThread(() =>
        {
            if (_timer != 0) GLib.Functions.SourceRemove(_timer);
            _timer = 0;
            _activeSubscription?.Dispose();
            _activeSubscription = null;
        });
    }

    private static async Task StartAsync(IOrganizationShellCoordinator coordinator)
    {
        try { await coordinator.StartAsync(); }
        catch (Exception exception) { Serilog.Log.Warning(exception, "[Organization] The shell could not read the organization state."); }
    }

    // Raised on the main thread.
    private void StateChanged(object? sender, EventArgs args)
    {
        if (!_stopped) _ = PromptThenShowNoticesAsync();
    }

    // A notice shown under the app lock prompt would go unseen, so the notices wait for the prompt to close.
    private async Task PromptThenShowNoticesAsync()
    {
        try
        {
            _promptTask = _promptTask is { IsCompleted: false } running ? running : PromptForRequiredAppLockAsync();
            await _promptTask;
            if (_coordinator is not { } coordinator) return;
            await Task.Delay(coordinator.NoticeDelay);
            await WaitForShellAsync();
            await dispatcher.ExecuteOnUIThread(ShowNotices);
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "[Organization] The organization notices could not be shown.");
        }
    }

    private void ShowNotices()
    {
        if (_stopped || _coordinator is not { } coordinator || !IsShellOpen()) return;
        var dialogs = services.GetRequiredService<IMailDialogService>();
        foreach (var notice in coordinator.TakeDueNotices())
            dialogs.InfoBarMessage(notice.Title, notice.Message, notice.Type, notice.ActionText, () => Open(notice));
    }

    private void Open(OrganizationNotice notice)
    {
        if (notice.Target is { } target) _ = services.GetRequiredService<IExternalLauncher>().LaunchUriAsync(target);
        else _ = services.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.BusinessPage, null);
    }

    /// <summary>
    /// A Wino Business organization that requires the app lock asks once per session to set it up. It is not a hard
    /// block: the App lock page then refuses to turn the lock off.
    /// </summary>
    private async Task PromptForRequiredAppLockAsync()
    {
        if (_isAppLockPromptShown || _stopped || _coordinator is not { ShouldPromptForAppLock: true } coordinator) return;
        _isAppLockPromptShown = true;

        await WaitForShellAsync();

        if (_stopped || !IsShellOpen() || !coordinator.ShouldPromptForAppLock)
        {
            _isAppLockPromptShown = false;
            return;
        }

        var confirmed = await services.GetRequiredService<IMailDialogService>().ShowConfirmationDialogAsync(
            string.Format(Translator.Business_AppLockRequiredMessage, coordinator.Current.OrganizationName),
            Translator.Business_AppLockRequiredTitle,
            Translator.Business_AppLockRequiredButton);
        if (confirmed && !_stopped) await services.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.AppLockPage, null);
    }

    // At start the state can arrive before the main window exists, and a dialog or a message without a window is lost.
    // The welcome page counts: a member with no mail account yet still gets the prompt and the notices.
    private async Task WaitForShellAsync()
    {
        for (var attempt = 0; attempt < ShellWaitAttempts && !_stopped && !IsShellOpen(); attempt++)
            await Task.Delay(ShellWaitStep);
    }

    private bool IsShellOpen()
        => services.GetService<GtkNavigationService>()?.MainWindow is not null && services.GetService<AppLockCoordinator>() is not { IsLocked: true };
}
