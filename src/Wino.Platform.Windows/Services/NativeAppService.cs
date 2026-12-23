using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Platform;
using Microsoft.UI.Input;
using Serilog;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Telemetry;
using Wino.Platform.Windows;
using Wino.Platform.Windows.Extensions;
using Wino.Platform.Windows.Helpers;
using Wino.Platform.Windows.Interfaces;
using Wino.Platform.Windows.Models;



#if WINDOWS_UWP
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
#endif

namespace Wino.Platform.Windows.Services;

/// <summary>
/// Single owner of the stateless Windows platform capabilities the app needs: launching, clipboard,
/// keyboard state, startup task, notification sound, taskbar and shell presence state.
/// </summary>
public partial class NativeAppService : INativeAppService, IAppMetadataService, IUserPresenceStateProvider, IExternalLauncher, IClipboardService, IShortcutPlatformService, ITaskCompletionSound,
    IStartupIntegrationService, IReaderRuntimeService
{
    private readonly IWindowsThreadQueue? _platformDispatcher;
    private readonly Func<Task> _syncSessionStartRegistrationAsync;

    /// <param name="platformDispatcher">The queue of the thread that constructs the service, or null when that thread has none.</param>
    /// <param name="syncSessionStartRegistrationAsync">Makes the session-start trigger follow the startup task's state.</param>
    public NativeAppService(IWindowsThreadQueue? platformDispatcher,
                            Func<Task> syncSessionStartRegistrationAsync)
    {
        _platformDispatcher = platformDispatcher;
        _syncSessionStartRegistrationAsync = syncSessionStartRegistrationAsync;
    }

    public ModifierKeys PrimaryCommandModifier => ModifierKeys.Control;

    // WinUI turns caret browsing on with F7 and asks about it in its own dialog; the key never reaches the app.
    public bool IsReservedByPlatform(string key, ModifierKeys modifierKeys)
        => modifierKeys == ModifierKeys.None && string.Equals(key?.Trim(), "F7", StringComparison.OrdinalIgnoreCase);

    void ITaskCompletionSound.Play() => PlayTaskCompletionSound();

    Task<StartupBehaviorResult> IStartupIntegrationService.GetCurrentBehaviorAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return GetCurrentStartupBehaviorAsync();
    }

    Task<StartupBehaviorResult> IStartupIntegrationService.SetEnabledAsync(bool isEnabled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ToggleStartupBehavior(isEnabled);
    }

    Task<bool> IReaderRuntimeService.IsAvailableAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(true);
    }

    async Task<PlatformOperationResult> IExternalLauncher.LaunchFileAsync(string path, CancellationToken cancellationToken)
        => await RunPlatformOperationAsync(async () => await LaunchFileAsync(path), cancellationToken);

    async Task<PlatformOperationResult> IExternalLauncher.LaunchUriAsync(Uri uri, CancellationToken cancellationToken)
        => await RunPlatformOperationAsync(async () =>
        {
            if (!await LaunchUriAsync(uri))
                throw new InvalidOperationException("Windows declined to open the URI.");
        }, cancellationToken);

    async Task<PlatformOperationResult> IExternalLauncher.LaunchFolderAsync(string path, CancellationToken cancellationToken)
        => await RunPlatformOperationAsync(() => ExecuteOnPlatformThreadAsync(async () =>
        {
            if (!await Launcher.LaunchFolderPathAsync(path))
                throw new InvalidOperationException("Windows declined to open the folder.");

            return true;
        }, cancellationToken), cancellationToken);

    async Task<PlatformOperationResult> IClipboardService.CopyTextAsync(string text, CancellationToken cancellationToken)
        => await RunPlatformOperationAsync(() => ExecuteOnPlatformThreadAsync(async () =>
        {
            await CopyClipboardAsync(text);
            return true;
        }, cancellationToken), cancellationToken);

    async Task<PlatformOperationResult> IClipboardService.CopyFilesAsync(IReadOnlyList<string> filePaths, CancellationToken cancellationToken)
        => await RunPlatformOperationAsync(() => ExecuteOnPlatformThreadAsync(async () =>
        {
            var items = new List<IStorageItem>(filePaths.Count);

            foreach (var filePath in filePaths)
                items.Add(await StorageFile.GetFileFromPathAsync(filePath));

            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetStorageItems(items);

            Clipboard.SetContent(package);

            try
            {
                Clipboard.Flush();
            }
            catch (Exception ex)
            {
                // The files are already on the clipboard; without the flush they only stop being available when Wino exits.
                Log.Warning(ex, "The copied files could not be flushed to the clipboard.");
            }

            return true;
        }, cancellationToken), cancellationToken);

    private static async Task<PlatformOperationResult> RunPlatformOperationAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await operation();
            return new(PlatformOperationStatus.Succeeded);
        }
        catch (OperationCanceledException)
        {
            return new(PlatformOperationStatus.Cancelled);
        }
        catch (PlatformNotSupportedException ex)
        {
            return new(PlatformOperationStatus.Unavailable, ex.Message);
        }
        catch (Exception ex)
        {
            return new(PlatformOperationStatus.Failed, ex.Message);
        }
    }

    internal async Task<T> ExecuteOnPlatformThreadAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_platformDispatcher == null)
            throw new PlatformNotSupportedException("The Windows platform dispatcher is unavailable.");

        if (_platformDispatcher.HasThreadAccess)
            return await operation();

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_platformDispatcher.TryEnqueue(async () =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(await operation());
            }
            catch (OperationCanceledException)
            {
                completion.TrySetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        }))
        {
            throw new PlatformNotSupportedException("The Windows platform dispatcher is shutting down.");
        }

        // Accepted native work must finish before its caller releases associated state.
        return await completion.Task;
    }
    private const uint AbmGetTaskbarPosition = 0x00000005;
    private const string WinoStartupTaskId = "WinoStartupId";

    public Func<IntPtr> GetCoreWindowHwnd { get; set; } = static () => IntPtr.Zero;

    public string GetWebAuthenticationBrokerUri()
    {
#if WINDOWS_UWP
        return WebAuthenticationBroker.GetCurrentApplicationCallbackUri().AbsoluteUri;
#endif

        return string.Empty;
    }

    public async Task LaunchFileAsync(string filePath)
    {
        var file = await StorageFile.GetFileFromPathAsync(filePath);

        if (!await Launcher.LaunchFileAsync(file))
            throw new InvalidOperationException("Windows declined to open the file.");
    }

    public async Task<bool> LaunchUriAsync(Uri uri)
    {
        // Launcher (ShellExecute) lets Windows hand the address to the default browser or browser picker
        // through its registered command. Pass the escaped form: Uri.ToString() decodes %20 into spaces,
        // which the receiving command line splits. Launcher must be called from the UI (ASTA) thread, and
        // the Gmail sign-in reaches this method from a background thread.
        var target = uri.IsAbsoluteUri ? new Uri(uri.AbsoluteUri) : uri;

        try
        {
            return await ExecuteOnPlatformThreadAsync(async () => await Launcher.LaunchUriAsync(target), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Windows could not launch a {Scheme} address.", target.IsAbsoluteUri ? target.Scheme : "relative");
            return false;
        }
    }

    public string AppVersion
    {
        get
        {
            var version = Package.Current.Id.Version;
            return string.Format("{0}.{1}.{2}.{3}", version.Major, version.Minor, version.Build, version.Revision);
        }
    }

    public string PackageName => Package.Current.Id.Name;

#if DEBUG
    public string BuildConfiguration => AppTelemetryMetadata.GetBuildConfiguration(isDebug: true);
    public string SentryEnvironment => AppTelemetryMetadata.GetEnvironment(isDebug: true);
#else
    public string BuildConfiguration => AppTelemetryMetadata.GetBuildConfiguration(isDebug: false);
    public string SentryEnvironment => AppTelemetryMetadata.GetEnvironment(isDebug: false);
#endif

    public string SentryRelease => AppTelemetryMetadata.GetRelease(AppVersion);

    public string SentryDist => AppTelemetryMetadata.NormalizeAppVersion(AppVersion);
    public string PlatformDisplayName => "Windows";

    public WindowsAppDistribution Distribution => Wino.NotificationHost.Contracts.ReleaseIdentity.Current.Distribution switch
    {
        "Sideload" => WindowsAppDistribution.Sideload,
        "Beta" => WindowsAppDistribution.Beta,
        "Debug" => WindowsAppDistribution.Debug,
        _ => WindowsAppDistribution.Store
    };

    public Task CopyClipboardAsync(string text)
    {
        var package = new DataPackage();
        package.SetText(text);

        Clipboard.SetContent(package);

        return Task.CompletedTask;
    }

    public bool IsCtrlKeyPressed()
        => InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);

    public bool IsShiftKeyPressed()
        => InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);

    public async Task<StartupBehaviorResult> ToggleStartupBehavior(bool isEnabled)
    {
        try
        {
            var task = await StartupTask.GetAsync(WinoStartupTaskId);

            if (isEnabled)
            {
                await task.RequestEnableAsync();
            }
            else
            {
                task.Disable();
            }

            // The session-start trigger follows the startup task's state.
            await _syncSessionStartRegistrationAsync();
        }
        catch (Exception)
        {
            Log.Error("Error toggling startup behavior");
        }

        return await GetCurrentStartupBehaviorAsync();
    }

    public async Task<StartupBehaviorResult> GetCurrentStartupBehaviorAsync()
    {
        try
        {
            var task = await StartupTask.GetAsync(WinoStartupTaskId);

            return task.State.AsStartupBehaviorResult();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error getting startup behavior");

            return StartupBehaviorResult.Fatal;
        }
    }

    public void PlayTaskCompletionSound() => NotificationSoundPlayer.Play(NotificationSoundEvent.Default);

    #region IUserPresenceStateProvider

    // Reads the shell notification state. There is no WinUI API for Focus assist, so this is the
    // supported Win32 route. The interface stays separate so notification policy remains unit-testable.

    private enum UserNotificationState
    {
        NotPresent = 1,
        Busy = 2,
        RunningDirect3dFullScreen = 3,
        PresentationMode = 4,
        AcceptsNotifications = 5,
        QuietTime = 6,
        App = 7
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out UserNotificationState state);

    public bool IsPresenting()
    {
        var state = GetUserNotificationState();

        return state is UserNotificationState.PresentationMode
            or UserNotificationState.RunningDirect3dFullScreen
            or UserNotificationState.Busy;
    }

    public bool IsSystemQuietTimeActive() => GetUserNotificationState() == UserNotificationState.QuietTime;

    private static UserNotificationState GetUserNotificationState()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0 ? state : UserNotificationState.AcceptsNotifications;
        }
        catch (Exception)
        {
            // The shell call is unavailable in some session states. Treat it as "nothing special is
            // happening" rather than suppressing every notification.
            return UserNotificationState.AcceptsNotifications;
        }
    }

    #endregion

    public WindowsTaskbarPosition GetTaskbarPosition()
    {
        var data = new APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>()
        };

        if (SHAppBarMessage(AbmGetTaskbarPosition, ref data) == UIntPtr.Zero ||
            !Enum.IsDefined(typeof(WindowsTaskbarPosition), (int)data.uEdge))
        {
            return WindowsTaskbarPosition.Bottom;
        }

        return (WindowsTaskbarPosition)data.uEdge;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref APPBARDATA data);
}
