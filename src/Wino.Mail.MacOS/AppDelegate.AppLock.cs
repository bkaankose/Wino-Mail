using AppKit;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Platform.MacOS.Services;

namespace Wino.Mail.MacOS;

/// <summary>
/// The app lock (PIN only): the PIN prompt the shared lock service asks for before a sensitive step, and the cover
/// over the main window while the session is locked (<see cref="MacAppLockCoordinator"/>). Menu commands and
/// shortcuts find no shell while it shows (<see cref="Shell"/>, <see cref="Navigate"/>).
/// </summary>
public sealed partial class AppDelegate
{
    private MacAppLockCoordinator? _appLock;

    /// <summary>The main window is covered by the app lock.</summary>
    internal bool IsAppLocked => _appLock?.IsLocked == true;

    partial void AppLockServicesReady()
    {
        if (_services is not { } services) return;
        _ = _dispatcher.ExecuteOnUIThread(() =>
        {
            if (_terminating) return;
            var dialogs = (AppKitDialogService)services.GetRequiredService<IMailDialogService>();
            services.GetRequiredService<MacAppLockPlatform>().Prompt = dialogs.ShowAppLockVerificationAsync;
            _appLock = services.GetRequiredService<MacAppLockCoordinator>();
            _appLock.Start(_window);
#if DEBUG
            RegisterAppLockDebugCommands(services);
#endif
        });
    }

    partial void MainWindowChanged(NSWindow window) => _appLock?.WindowChanged(window);

#if DEBUG
    /// <summary>
    /// "applock status|lock|unlock PIN|on PIN|off|verify" checks the lock without the window. "on" and "off" change the
    /// stored lock directly (Debug only), so a headless check never needs the Settings page.
    /// </summary>
    private void RegisterAppLockDebugCommands(IServiceProvider services)
    {
        var appLock = services.GetRequiredService<IAppLockService>();
        MacDebugBridge.Register("applock", async args =>
        {
            var command = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
            var pin = args.Length > 1 ? args[1] : string.Empty;
            switch (command)
            {
                case "lock":
                    appLock.LockSession();
                    break;
                case "unlock":
                    if (_appLock?.Overlay is not { } overlay) return "not covered";
                    await _dispatcher.ExecuteOnUIThread(() => overlay.DebugSubmitAsync(pin));
                    await Task.Delay(1500);
                    break;
                case "on":
                    if (!appLock.EnableWithPin(pin)) return "refused";
                    appLock.UnlockSession();
                    break;
                case "off":
                    appLock.Disable();
                    break;
                case "readonly":
                    appLock.SetNotificationsReadOnly(pin != "off");
                    break;
                case "close":
                    await _dispatcher.ExecuteOnUIThread(() => _window?.PerformClose(null));
                    await Task.Delay(500);
                    break;
                case "show":
                    await _dispatcher.ExecuteOnUIThread(ShowMainWindow);
                    await Task.Delay(500);
                    break;
                case "verify-start":
                    _ = appLock.RequestVerificationAsync();
                    await Task.Delay(1000);
                    break;
                case "verify-cancel":
                    await _dispatcher.ExecuteOnUIThread(() =>
                    {
                        foreach (var window in NSApplication.SharedApplication.DangerousWindows.OfType<NSWindow>())
                            if (window.AttachedSheet is { } sheet) { window.EndSheet(sheet); sheet.OrderOut(null); }
                    });
                    break;
                case "verify":
                    // Shows the PIN sheet the Settings page uses before a change.
                    return "verified=" + await appLock.RequestVerificationAsync();
            }
            string state = string.Empty;
            await _dispatcher.ExecuteOnUIThread(() => state =
                $"supported={appLock.IsSupported} enabled={appLock.IsEnabled} locked={appLock.IsLocked} readonly={appLock.AreNotificationsReadOnly} " +
                $"covered={_appLock?.IsLocked == true} setup={_appLock?.IsSetupRequired == true} error='{_appLock?.Overlay?.ErrorText}' " +
                $"throttled={_appLock?.Overlay?.IsThrottled == true} title='{_window?.Title}' subtitle='{_window?.Subtitle}' " +
                $"toolbar={_window?.Toolbar?.Visible} key={NSApplication.SharedApplication.KeyWindow?.Title} visible=[" +
                string.Join(", ", NSApplication.SharedApplication.DangerousWindows.OfType<NSWindow>().Where(window => window.IsVisible && window.StyleMask.HasFlag(NSWindowStyle.Titled)).Select(window => window.GetType().Name + ":" + window.Title)) + "]");
            return state;
        });
    }
#endif
}
