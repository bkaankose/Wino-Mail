using Android.OS;
using Android.Widget;
using Google.Android.Material.Snackbar;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Organizations;
using Wino.Mail.Android.Infrastructure;

namespace Wino.Mail.Android;

/// <summary>
/// The Android side of <see cref="IOrganizationShellCoordinator"/> (Windows ShellWindow): the first read once the runtime
/// started, a refresh when the app comes to the foreground, the coordinator's one-minute timer only while an activity is
/// started, and the due notices as snackbars in the coordinator's order, one at a time. Android has no app lock, so the
/// app lock prompt and setup screen never apply. Without an organization the coordinator returns at once, so the
/// personal path costs one check per minute in the foreground.
/// </summary>
internal sealed class OrganizationLifecycleHook
{
    private readonly IServiceProvider _services;
    private readonly AndroidActivityTracker _activities;
    private readonly Handler _handler = new(Looper.MainLooper!);
    private readonly Queue<OrganizationNotice> _notices = new();
    private IOrganizationShellCoordinator? _shell;
    private Java.Lang.IRunnable? _tick;
    private bool _foreground;
    private bool _showing;

    public OrganizationLifecycleHook(IServiceProvider services, AndroidActivityTracker activities)
    {
        _services = services;
        _activities = activities;
#if DEBUG
        Current = this;
#endif
    }

#if DEBUG
    /// <summary>The hook of this process, for <c>DebugCommand --es command orgnotice</c>.</summary>
    public static OrganizationLifecycleHook? Current { get; private set; }

    /// <summary>Queues notices as if the coordinator had returned them (Debug only).</summary>
    public void DebugShow(params OrganizationNotice[] notices) => _handler.Post(() =>
    {
        foreach (var notice in notices) _notices.Enqueue(notice);
        ShowNext();
    });
#endif

    /// <summary>The runtime started: resolves the coordinator (which starts the organization service) and reads the state.</summary>
    public void Start()
    {
        if (_shell is not null) return;
        try
        {
            var shell = _services.GetRequiredService<IOrganizationShellCoordinator>();
            if (!shell.IsEnabled) return;
            _shell = shell;
            shell.StateChanged += StateChanged;
            _ = StartShellAsync(shell);
            _handler.Post(() => { if (_foreground) StartTimer(); });
        }
        catch (Exception error) { Serilog.Log.Warning(error, "[Organization] The shell hook could not start."); }
    }

    private static async Task StartShellAsync(IOrganizationShellCoordinator shell)
    {
        try { await shell.StartAsync(); }
        catch (Exception error) { Serilog.Log.Warning(error, "[Organization] The first organization read failed."); }
    }

    /// <summary>Called on the main thread when the first activity starts.</summary>
    public void EnterForeground()
    {
        _foreground = true;
        if (_shell is not { } shell) return;
        shell.OnForeground();
        StartTimer();
        ShowNext();
    }

    /// <summary>Called on the main thread when the last activity stops.</summary>
    public void EnterBackground()
    {
        _foreground = false;
        StopTimer();
    }

    private void StartTimer()
    {
        if (_shell is not { } shell || _tick is not null) return;
        var interval = (long)shell.RefreshTimerInterval.TotalMilliseconds;
        Java.Lang.IRunnable? tick = null;
        tick = new Java.Lang.Runnable(() =>
        {
            if (!ReferenceEquals(_tick, tick)) return;
            shell.OnRefreshTimerTick();
            _handler.PostDelayed(tick!, interval);
        });
        _tick = tick;
        _handler.PostDelayed(tick, interval);
    }

    private void StopTimer()
    {
        if (_tick is null) return;
        _handler.RemoveCallbacks(_tick);
        _tick = null;
    }

    // Raised on the UI thread. The organization state often changes right after a sign-in, whose own message would
    // take the snackbar the same moment, so the notices wait the coordinator's delay.
    private void StateChanged(object? sender, EventArgs args)
    {
        if (_shell is not { } shell) return;
        _handler.PostDelayed(() =>
        {
            try
            {
                foreach (var notice in shell.TakeDueNotices()) _notices.Enqueue(notice);
                ShowNext();
            }
            catch (Exception error) { Serilog.Log.Warning(error, "[Organization] The organization notices could not be shown."); }
        }, (long)shell.NoticeDelay.TotalMilliseconds);
    }

    /// <summary>Shows the next notice once the previous one is gone; notices wait while no activity is on screen.</summary>
    private void ShowNext()
    {
        if (_showing || _notices.Count == 0 || !_foreground) return;
        if (_activities.Current is not { IsFinishing: false } activity) return;
        var anchor = activity.FindViewById(Resource.Id.wino_root) ?? activity.Window?.DecorView;
        if (anchor is null) return;

        var notice = _notices.Dequeue();
        var text = string.IsNullOrWhiteSpace(notice.Title) ? notice.Message
            : string.IsNullOrWhiteSpace(notice.Message) ? notice.Title
            : $"{notice.Title}\n{notice.Message}";
        var snackbar = Snackbar.Make(anchor, text, Snackbar.LengthIndefinite);
        if (snackbar.View.FindViewById<TextView>(Resource.Id.snackbar_text) is { } label) label.SetMaxLines(6);
        snackbar.SetDuration(10000);
        if (!string.IsNullOrWhiteSpace(notice.ActionText))
            snackbar.SetAction(notice.ActionText, _ => Open(notice));
        snackbar.AddCallback(new Dismissed(() =>
        {
            _showing = false;
            _handler.Post(ShowNext);
        }));
        _showing = true;
        snackbar.Show();
    }

    private void Open(OrganizationNotice notice)
    {
        try
        {
            if (notice.Target is { } target)
                _ = _services.GetRequiredService<IExternalLauncher>().LaunchUriAsync(target);
            else
                _ = _services.GetRequiredService<AndroidNavigationService>().ShowSettingsPageAsync(WinoPage.BusinessPage, null);
        }
        catch (Exception error) { Serilog.Log.Warning(error, "[Organization] The notice action failed."); }
    }

    private sealed class Dismissed(Action dismissed) : Snackbar.Callback
    {
        public override void OnDismissed(Snackbar? transientBottomBar, int @event) => dismissed();
    }
}
