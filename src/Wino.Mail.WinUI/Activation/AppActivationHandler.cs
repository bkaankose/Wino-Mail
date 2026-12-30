using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Windows.ApplicationModel.Activation;
using Wino.Core.Activation;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Launch;
using Wino.Mail.WinUI;
using WinRT;

namespace Wino.Mail.WinUI.Activation;

internal sealed class AppActivationHandler
{
    private readonly IAppActivationHandlerHost _host;
    private readonly AppNotificationHandler _notificationHandler;

    public AppActivationHandler(IAppActivationHandlerHost host, AppNotificationHandler notificationHandler)
    {
        _host = host;
        _notificationHandler = notificationHandler;
    }

    /// <param name="activationArgs">
    /// The process activation, or null when it is unavailable (the COM server went away, or a
    /// migration replaced it with a plain-data snapshot). Null routes on the launch arguments only.
    /// </param>
    public async Task HandleLaunchAsync(Microsoft.UI.Xaml.LaunchActivatedEventArgs launchArgs,
                                        AppActivationArguments? activationArgs)
    {
        var route = ResolveLaunchActivationRoute(launchArgs, activationArgs);

        if (route.RequiresAppHostInfrastructure)
        {
            await _host.EnsureAppHostInfrastructureAsync();
        }

        await HandleLaunchActivationRouteAsync(route);
    }

    public async Task HandleRedirectedActivationAsync(AppActivationArguments args)
    {
        var route = ResolveRedirectedActivationRoute(args);

        await HandleResolvedRedirectedActivationAsync(route);
    }

    public async Task HandleResolvedRedirectedActivationAsync(RedirectedActivationRoute route)
    {

        await _host.EnsureActivationInfrastructureAsync();

        await HandleRedirectedActivationRouteAsync(route);
    }

    private LaunchActivationRoute ResolveLaunchActivationRoute(Microsoft.UI.Xaml.LaunchActivatedEventArgs launchArgs,
                                                               AppActivationArguments? activationArgs)
    {
        try
        {
            return ResolveLaunchActivationRouteCore(launchArgs, activationArgs);
        }
        catch (COMException ex) when (activationArgs != null)
        {
            // AppActivationArguments is a COM proxy. Its server can be gone (0x800706BA, RPC server
            // unavailable), which made reading Kind or Data crash the launch. Route on the launch
            // arguments alone; that is a standard launch unless they carry a toast payload.
            _host.LogActivation($"Activation arguments are unavailable (0x{ex.HResult:X8}). Routing on launch arguments only.");
            return ResolveLaunchActivationRouteCore(launchArgs, null);
        }
    }

    private LaunchActivationRoute ResolveLaunchActivationRouteCore(Microsoft.UI.Xaml.LaunchActivatedEventArgs launchArgs,
                                                                   AppActivationArguments? activationArgs)
    {
        if (TryCreateForwardedNotificationActivationRoute(launchArgs, activationArgs, out var forwardedNotificationRoute))
            return forwardedNotificationRoute;

        if (TryCreateStartupNotificationActivationRoute(launchArgs, activationArgs, out var startupNotificationRoute))
            return startupNotificationRoute;

        if (activationArgs?.Kind == ExtendedActivationKind.StartupTask)
            return new LaunchActivationRoute(AppActivationPath.StartupTask, launchArgs, activationArgs);

        if (SessionStartActivation.IsCurrentProcess)
            return new LaunchActivationRoute(AppActivationPath.SessionStart, launchArgs, activationArgs);

        if (IsBillingSuccessProtocol(activationArgs))
            return new LaunchActivationRoute(AppActivationPath.BillingSuccessProtocol, launchArgs, activationArgs);

        if (TryGetWinoAccountAuthCallback(activationArgs, out var launchAuthCallback))
            return new LaunchActivationRoute(AppActivationPath.WinoAccountAuthCallbackProtocol, launchArgs, activationArgs, WinoAccountAuthCallback: launchAuthCallback);

        if (activationArgs?.Kind == ExtendedActivationKind.ShareTarget &&
            _host.TryMarkInitialShareActivationHandled())
        {
            return new LaunchActivationRoute(AppActivationPath.ShareTarget, launchArgs, activationArgs);
        }

        if (TryCreateMailToUri(activationArgs, out var mailToUri))
        {
            return new LaunchActivationRoute(
                AppActivationPath.MailToProtocol,
                launchArgs,
                activationArgs,
                MailToUri: mailToUri);
        }

        var fileMode = WinoApplicationMode.Mail;
        string[] filePaths = [];
        var isFileActivation = activationArgs != null &&
                               SecondaryEntryBootstrapActivation.TryGetSupportedFileActivation(activationArgs, out fileMode, out filePaths);

        // A message file opens in its own window, which needs no account.
        if (isFileActivation && fileMode == WinoApplicationMode.Mail)
        {
            return new LaunchActivationRoute(
                AppActivationPath.FileImport,
                launchArgs,
                activationArgs,
                ActivationMode: fileMode,
                FilePaths: filePaths);
        }

        // Calendar, To Do and People entries and their files open their mode in the shell, which needs an account.
        if (!_host.HasConfiguredAccounts)
        {
            Program.TryConsumePendingBootstrapActivation(out _);
            return new LaunchActivationRoute(AppActivationPath.WelcomeWithoutAccounts, launchArgs, activationArgs);
        }

        if (Program.TryConsumePendingBootstrapActivation(out var pendingBootstrapActivation) &&
            CanHandlePendingBootstrapActivation(pendingBootstrapActivation))
        {
            return new LaunchActivationRoute(
                AppActivationPath.SecondaryEntryBootstrap,
                launchArgs,
                activationArgs,
                PendingBootstrapActivation: pendingBootstrapActivation);
        }

        if (isFileActivation)
        {
            return new LaunchActivationRoute(
                AppActivationPath.FileImport,
                launchArgs,
                activationArgs,
                ActivationMode: fileMode,
                FilePaths: filePaths);
        }

        if (ToastActivationResolver.TryParse(launchArgs.Arguments, out var launchToastArguments) &&
            _host.TryMarkInitialNotificationActivationHandled())
        {
            return new LaunchActivationRoute(
                AppActivationPath.ToastLaunch,
                launchArgs,
                activationArgs,
                ToastArguments: launchToastArguments);
        }

        return new LaunchActivationRoute(AppActivationPath.StandardLaunch, launchArgs, activationArgs);
    }

    private bool TryCreateForwardedNotificationActivationRoute(
        Microsoft.UI.Xaml.LaunchActivatedEventArgs launchArgs,
        AppActivationArguments? activationArgs,
        out LaunchActivationRoute route)
    {
        route = default;

        var forwardedArguments = activationArgs?.Kind == ExtendedActivationKind.Launch &&
                                 activationArgs.Data is ILaunchActivatedEventArgs appLaunchArgs
            ? appLaunchArgs.Arguments
            : launchArgs.Arguments;

        if (!ForwardedNotificationActivationStore.TryRead(forwardedArguments, deleteAfterRead: true, out var activation))
            return false;

        _notificationHandler.TryResolveActivationRoute(
            activation.Argument,
            new Dictionary<string, string>(activation.UserInput),
            out var notificationRoute);

        route = new LaunchActivationRoute(
            AppActivationPath.ForwardedAppNotification,
            launchArgs,
            activationArgs,
            NotificationRoute: notificationRoute,
            ForwardedNotificationActivation: activation);
        return true;
    }

    [DynamicWindowsRuntimeCast(typeof(AppNotificationActivatedEventArgs))]
    private bool TryCreateStartupNotificationActivationRoute(Microsoft.UI.Xaml.LaunchActivatedEventArgs launchArgs,
                                                             AppActivationArguments? activationArgs,
                                                             out LaunchActivationRoute route)
    {
        route = default;

        if (activationArgs == null ||
            activationArgs.Kind != ExtendedActivationKind.AppNotification ||
            activationArgs.Data is not AppNotificationActivatedEventArgs notificationArgs ||
            !_host.TryMarkInitialNotificationActivationHandled())
        {
            return false;
        }

        _notificationHandler.TryResolveActivationRoute(notificationArgs, out var notificationRoute);

        route = new LaunchActivationRoute(
            AppActivationPath.AppNotification,
            launchArgs,
            activationArgs,
            AppNotificationArgs: notificationArgs,
            NotificationRoute: notificationRoute);

        return true;
    }

    private async Task HandleLaunchActivationRouteAsync(LaunchActivationRoute route)
    {
        _host.LogActivation($"Handling launch activation path: {ActivationPathNames.GetDisplayName(route.Path)}.");

        switch (route.Path)
        {
            case AppActivationPath.AppNotification:
                await _notificationHandler.HandleStartupActivationAsync(route);
                break;
            case AppActivationPath.ForwardedAppNotification:
                if (route.ForwardedNotificationActivation != null)
                {
                    await _notificationHandler.HandleForwardedActivationAsync(
                        route.ForwardedNotificationActivation,
                        route.NotificationRoute);
                }
                break;
            case AppActivationPath.StartupTask:
                _host.CompleteStartupTaskLaunch(_host.HasConfiguredAccounts);
                break;
            case AppActivationPath.SessionStart:
                // The StartupTask is the user's startup switch (Settings > Apps > Startup). The trigger only
                // starts the application earlier than that switch would, never against it.
                if (!await SessionStartActivation.IsStartupEnabledAsync())
                {
                    _host.LogActivation("Session-start launch while startup is disabled. Removing the trigger and exiting.");
                    SessionStartActivation.Unregister();
                    _host.ExitApplication();
                    break;
                }

                _host.CompleteStartupTaskLaunch(_host.HasConfiguredAccounts);
                break;
            case AppActivationPath.WelcomeWithoutAccounts:
                await _host.LaunchWelcomeWindowAsync();
                break;
            case AppActivationPath.ShareTarget:
                _host.LogActivation("Processing share target activation from OnLaunched.");
                if (route.ActivationArgs is not { } shareActivationArgs ||
                    !await _host.HandleShareTargetActivationAsync(shareActivationArgs, activateWindow: true))
                {
                    await _host.CompleteStandardLaunchAsync(route.LaunchArgs, _host.HasConfiguredAccounts);
                }
                break;
            case AppActivationPath.MailToProtocol:
                _host.LogActivation("Processing mailto protocol activation from OnLaunched.");
                if (route.MailToUri == null ||
                    !await _host.HandleMailToProtocolActivationAsync(route.MailToUri, activateWindow: true))
                {
                    await _host.CompleteStandardLaunchAsync(route.LaunchArgs, _host.HasConfiguredAccounts);
                }
                break;
            case AppActivationPath.BillingSuccessProtocol:
                _host.LogActivation("Processing billing success protocol activation from OnLaunched.");
                await _host.HandleBillingSuccessProtocolActivationAsync(activateWindow: true);
                break;
            case AppActivationPath.WinoAccountAuthCallbackProtocol:
                // A fresh process has no sign-in waiting for this redirect; deliver it anyway (it logs) and open the app.
                _host.LogActivation("Processing Wino Account sign-in callback protocol activation from OnLaunched.");
                _host.HandleWinoAccountAuthCallbackActivation(route.WinoAccountAuthCallback);
                await _host.CompleteStandardLaunchAsync(route.LaunchArgs, _host.HasConfiguredAccounts);
                break;
            case AppActivationPath.SecondaryEntryBootstrap:
                if (route.PendingBootstrapActivation != null)
                {
                    _host.LogActivation($"Processing pending bootstrap activation. Kind: {route.PendingBootstrapActivation.Kind}, Mode: {route.PendingBootstrapActivation.Mode}");
                    if (!await _host.HandlePendingBootstrapActivationAsync(route.PendingBootstrapActivation))
                    {
                        await _host.CompleteStandardLaunchAsync(route.LaunchArgs, _host.HasConfiguredAccounts);
                    }
                }
                break;
            case AppActivationPath.FileImport:
                await _host.HandleFileActivationAsync(
                    route.ActivationMode,
                    route.FilePaths ?? [],
                    activateWindow: true);
                break;
            case AppActivationPath.ToastLaunch:
                _host.LogActivation($"Processing toast launch activation from OnLaunched. Arguments: {route.LaunchArgs.Arguments}");
                await _notificationHandler.HandleActivationAsync(route.ToastArguments!);
                break;
            case AppActivationPath.StandardLaunch:
                await _host.CompleteStandardLaunchAsync(route.LaunchArgs, _host.HasConfiguredAccounts);
                break;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(AppNotificationActivatedEventArgs))]
    public RedirectedActivationRoute ResolveRedirectedActivationRoute(AppActivationArguments args)
    {
        var activationMode = WinoApplicationMode.Mail;
        var shouldActivateWindow = args.Kind != ExtendedActivationKind.StartupTask;

        if (args.Kind == ExtendedActivationKind.Launch &&
            args.Data is ILaunchActivatedEventArgs sessionStartArgs &&
            SessionStartActivation.Matches(sessionStartArgs.Arguments))
        {
            return new RedirectedActivationRoute(AppActivationPath.SessionStart, args, activationMode, ShouldActivateWindow: false);
        }

        if (args.Kind == ExtendedActivationKind.Launch &&
            args.Data is ILaunchActivatedEventArgs forwardedLaunchArgs &&
            ForwardedNotificationActivationStore.TryRead(
                forwardedLaunchArgs.Arguments,
                deleteAfterRead: true,
                out var forwardedActivation))
        {
            _notificationHandler.TryResolveActivationRoute(
                forwardedActivation.Argument,
                new Dictionary<string, string>(forwardedActivation.UserInput),
                out var notificationRoute);

            return new RedirectedActivationRoute(
                AppActivationPath.ForwardedAppNotification,
                args,
                activationMode,
                notificationRoute.RequiresForegroundWindow,
                ForwardedNotificationActivation: forwardedActivation,
                NotificationRoute: notificationRoute);
        }

        if (args.Kind == ExtendedActivationKind.AppNotification &&
            args.Data is AppNotificationActivatedEventArgs notificationArgs)
        {
            ToastActivationResolver.TryParse(notificationArgs.Argument, out var notificationToastArguments);

            return new RedirectedActivationRoute(
                AppActivationPath.AppNotification,
                args,
                activationMode,
                shouldActivateWindow,
                ToastArguments: notificationToastArguments,
                UserInput: CopyUserInput(notificationArgs.UserInput));
        }

        if (args.Kind == ExtendedActivationKind.ShareTarget)
        {
            return new RedirectedActivationRoute(
                AppActivationPath.ShareTarget,
                args,
                WinoApplicationMode.Mail,
                shouldActivateWindow);
        }

        if (IsBillingSuccessProtocol(args))
        {
            return new RedirectedActivationRoute(
                AppActivationPath.BillingSuccessProtocol,
                args,
                WinoApplicationMode.Settings,
                shouldActivateWindow);
        }

        if (TryGetWinoAccountAuthCallback(args, out var authCallback))
        {
            return new RedirectedActivationRoute(
                AppActivationPath.WinoAccountAuthCallbackProtocol,
                args,
                WinoApplicationMode.Mail,
                shouldActivateWindow,
                WinoAccountAuthCallback: authCallback);
        }

        if (TryCreateMailToUri(args, out var mailToUri))
        {
            return new RedirectedActivationRoute(
                AppActivationPath.MailToProtocol,
                args,
                WinoApplicationMode.Mail,
                shouldActivateWindow,
                MailToUri: mailToUri);
        }

        if (SecondaryEntryBootstrapActivation.TryGetSupportedFileActivation(
                args,
                out var fileMode,
                out var filePaths))
        {
            return new RedirectedActivationRoute(
                AppActivationPath.FileImport,
                args,
                fileMode,
                shouldActivateWindow,
                FilePaths: filePaths);
        }

        if (args.Kind == ExtendedActivationKind.Launch &&
            args.Data is ILaunchActivatedEventArgs launchArgs)
        {
            // Read before the toast check, so a toast clicked with Ctrl never leaves the request for the next launch.
            var openInOwnWindow = Program.TryConsumeOwnWindowRequest();

            if (ToastActivationResolver.TryParse(launchArgs.Arguments, out var launchToastArguments))
            {
                return new RedirectedActivationRoute(
                    AppActivationPath.ToastLaunch,
                    args,
                    activationMode,
                    ToastActivationResolver.ShouldBringToForeground(launchToastArguments),
                    ToastArguments: launchToastArguments);
            }

            var launchArguments = launchArgs.Arguments;
            var shellActivationTileId = launchArgs.TileId;

            if (RedirectedLaunchActivationOverride.TryConsume(args, out var redirectedLaunchActivation))
            {
                activationMode = redirectedLaunchActivation.Mode;
                launchArguments = redirectedLaunchActivation.LaunchArguments;
                shellActivationTileId = redirectedLaunchActivation.TileId ?? shellActivationTileId;
            }

            activationMode = AppModeActivationResolver.Resolve(
                launchArguments,
                shellActivationTileId,
                null,
                activationMode);
            launchArguments = EnsureModeLaunchArgument(launchArguments, activationMode);

            return new RedirectedActivationRoute(
                AppActivationPath.StandardLaunch,
                args,
                activationMode,
                shouldActivateWindow,
                ShellActivationArguments: launchArguments,
                ShellActivationTileId: shellActivationTileId,
                OpenInOwnWindow: openInOwnWindow);
        }

        if (TryResolveActivationMode(args, activationMode, out var redirectedMode))
        {
            return new RedirectedActivationRoute(
                AppActivationPath.ModeActivation,
                args,
                redirectedMode,
                shouldActivateWindow,
                ShellActivationArguments: AppEntryConstants.GetModeLaunchArgument(redirectedMode));
        }

        return new RedirectedActivationRoute(
            args.Kind == ExtendedActivationKind.StartupTask ? AppActivationPath.StartupTask : AppActivationPath.StandardLaunch,
            args,
            activationMode,
            shouldActivateWindow);
    }

    private async Task HandleRedirectedActivationRouteAsync(RedirectedActivationRoute route)
    {
        _host.LogActivation($"Handling redirected activation path: {ActivationPathNames.GetDisplayName(route.Path)}.");

        if (route.Path == AppActivationPath.SessionStart)
        {
            // The trigger reached an instance that is already running. There is nothing to start.
            return;
        }

        if (route.Path == AppActivationPath.AppNotification)
        {
            if (route.ToastArguments != null)
            {
                _host.LogActivation("Processing redirected notification activation.");
                await _notificationHandler.HandleActivationAsync(route.ToastArguments, route.UserInput);
            }
            else
            {
                _host.LogActivation("Redirected app notification activation did not contain a toast payload.");
            }

            return;
        }

        if (route.Path == AppActivationPath.ShareTarget)
        {
            _host.LogActivation("Processing redirected share target activation.");
            await _host.HandleShareTargetActivationAsync(route.ActivationArgs, activateWindow: true);
            return;
        }

        if (route.Path == AppActivationPath.MailToProtocol)
        {
            _host.LogActivation("Processing redirected mailto protocol activation.");
            if (route.MailToUri != null)
            {
                await _host.HandleMailToProtocolActivationAsync(route.MailToUri, activateWindow: true);
            }
            return;
        }

        if (route.Path == AppActivationPath.BillingSuccessProtocol)
        {
            _host.LogActivation("Processing redirected billing success protocol activation.");
            await _host.HandleBillingSuccessProtocolActivationAsync(activateWindow: true);
            return;
        }

        if (route.Path == AppActivationPath.WinoAccountAuthCallbackProtocol)
        {
            // The sign-in dialog that opened the browser is still waiting; the window was already brought forward
            // by the redirection. Nothing waiting means a stale tab: just show the shell.
            _host.LogActivation("Processing redirected Wino Account sign-in callback protocol activation.");
            if (!_host.HandleWinoAccountAuthCallbackActivation(route.WinoAccountAuthCallback))
                await _host.ActivateRedirectedShellAsync(route);
            return;
        }

        if (route.Path == AppActivationPath.ToastLaunch)
        {
            _host.LogActivation("Processing redirected toast launch activation.");
            await _notificationHandler.HandleActivationAsync(route.ToastArguments!);
            return;
        }

        if (route.Path == AppActivationPath.ForwardedAppNotification)
        {
            if (route.ForwardedNotificationActivation != null)
            {
                await _notificationHandler.HandleForwardedActivationAsync(
                    route.ForwardedNotificationActivation,
                    route.NotificationRoute);
            }

            return;
        }

        if (route.Path == AppActivationPath.FileImport)
        {
            _host.LogActivation($"Processing redirected {route.ActivationMode} file import activation.");
            await _host.HandleFileActivationAsync(
                route.ActivationMode,
                route.FilePaths ?? [],
                activateWindow: route.ShouldActivateWindow);
            return;
        }

        await _host.ActivateRedirectedShellAsync(route);
    }

    private static bool CanHandlePendingBootstrapActivation(PendingBootstrapActivation pendingBootstrapActivation)
        => pendingBootstrapActivation.Mode is WinoApplicationMode.Calendar or WinoApplicationMode.Contacts or WinoApplicationMode.Tasks;

    private static bool TryCreateMailToUri(AppActivationArguments? activationArgs, out MailToUri? mailToUri)
    {
        mailToUri = null;

        if (activationArgs == null ||
            activationArgs.Kind != ExtendedActivationKind.Protocol ||
            activationArgs.Data is not IProtocolActivatedEventArgs { Uri: { } protocolUri } ||
            !string.Equals(protocolUri.Scheme, "mailto", System.StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            mailToUri = new MailToUri(protocolUri.AbsoluteUri);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetWinoAccountAuthCallback(AppActivationArguments? activationArgs, out Uri? callback)
    {
        callback = null;

        if (activationArgs?.Kind == ExtendedActivationKind.Protocol &&
            activationArgs.Data is IProtocolActivatedEventArgs { Uri: { } protocolUri } &&
            WinoAccountExternalAuth.IsCallback(protocolUri))
        {
            callback = protocolUri;
            return true;
        }

        return false;
    }

    private static bool IsBillingSuccessProtocol(AppActivationArguments? activationArgs)
    {
        return activationArgs?.Kind == ExtendedActivationKind.Protocol &&
               activationArgs.Data is IProtocolActivatedEventArgs protocolArgs &&
               WinoProtocolActivationResolver.IsBillingSuccess(protocolArgs.Uri);
    }

    private static IDictionary<string, string>? CopyUserInput(IDictionary<string, string>? userInput)
        => userInput == null ? null : new Dictionary<string, string>(userInput);

    private static string EnsureModeLaunchArgument(string? launchArguments, WinoApplicationMode mode)
    {
        return string.IsNullOrWhiteSpace(launchArguments)
            ? AppEntryConstants.GetModeLaunchArgument(mode)
            : launchArguments;
    }

    private static bool TryResolveActivationMode(AppActivationArguments activationArgs, WinoApplicationMode defaultMode, out WinoApplicationMode mode)
    {
        mode = defaultMode;

        if (activationArgs.Kind == ExtendedActivationKind.Protocol &&
            activationArgs.Data is IProtocolActivatedEventArgs protocolArgs)
        {
            var scheme = protocolArgs.Uri?.Scheme;

            if (string.Equals(scheme, "webcal", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scheme, "webcals", System.StringComparison.OrdinalIgnoreCase))
            {
                mode = WinoApplicationMode.Calendar;
                return true;
            }

            if (string.Equals(scheme, "mailto", System.StringComparison.OrdinalIgnoreCase) ||
                string.Equals(scheme, "google.pw.oauth2", System.StringComparison.OrdinalIgnoreCase) ||
                WinoAccountExternalAuth.IsCallback(protocolArgs.Uri))
            {
                mode = WinoApplicationMode.Mail;
                return true;
            }
        }

        if (activationArgs.Kind == ExtendedActivationKind.ShareTarget)
        {
            mode = WinoApplicationMode.Mail;
            return true;
        }

        if (activationArgs.Kind == ExtendedActivationKind.File &&
            activationArgs.Data is IFileActivatedEventArgs fileArgs)
        {
            var fileItem = fileArgs.Files?.FirstOrDefault();
            var extension = System.IO.Path.GetExtension(fileItem?.Name ?? string.Empty);

            if (string.Equals(extension, ".ics", System.StringComparison.OrdinalIgnoreCase))
            {
                mode = WinoApplicationMode.Calendar;
                return true;
            }

            if (string.Equals(extension, ".vcf", System.StringComparison.OrdinalIgnoreCase))
            {
                mode = WinoApplicationMode.Contacts;
                return true;
            }

            if (string.Equals(extension, ".eml", System.StringComparison.OrdinalIgnoreCase))
            {
                mode = WinoApplicationMode.Mail;
                return true;
            }
        }

        if (activationArgs.Kind == ExtendedActivationKind.Launch &&
            activationArgs.Data is ILaunchActivatedEventArgs launchArgs)
        {
            mode = AppModeActivationResolver.Resolve(launchArgs.Arguments, launchArgs.TileId, null, defaultMode);
            return true;
        }

        return false;
    }
}
