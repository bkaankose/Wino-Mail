// Portions adapted from Files Community's SystemTrayIcon implementation.
// Copyright (c) Files Community. Licensed under the MIT License.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Serilog;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using VirtualKey = Windows.System.VirtualKey;

namespace Wino.Mail.WinUI.Services;

internal sealed partial class NativeTrayIcon : IDisposable
{
    // A single click runs the primary action after this wait at the latest. Waiting out the whole
    // system double-click time (500 ms by default) made the companion feel slow to open. A slower
    // double-click still arrives as WM_LBUTTONDBLCLK and runs the double-click action afterwards.
    private const uint MaximumSingleClickDelayMilliseconds = 200;
    private const uint TrayCallbackMessage = 2048u;
    private const uint MenuCommandOpen = 1u;
    private const int ImageIcon = 1;
    private const int LoadFromFile = 0x0010;
    private const uint NotifyIconVersion4 = 4;
    private const uint CsDblClks = 0x0008;
    private const uint WmDestroy = 0x0002;
    private const uint WmLButtonDown = 0x0201;
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDoubleClick = 0x0203;
    private const uint NinKeySelect = 0x0401;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;
    private const uint WmHotKey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWindows = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    private const int PrimaryHotKeyId = 0x5749;
    private const int SecondaryHotKeyId = 0x574A;
    private const int SmMenuDropAlignment = 40;
    private const uint TpmReturnCmd = 0x0100;
    private const uint TpmLeftButton = 0x0000;
    private const uint TpmRightAlign = 0x0008;
    private const uint MfByCommand = 0x0000;
    private const uint MfString = 0x0000;
    private const uint MfSeparator = 0x0800;
    private const uint MfDisabled = 0x0002;
    private const uint MfGray = 0x0001;
    private const uint NifMessage = 0x00000001;
    private const uint NifIcon = 0x00000002;
    private const uint NifTip = 0x00000004;
    private const uint NifShowTip = 0x00000080;
    private const uint NifInfo = 0x00000010;
    private const uint NifGuid = 0x00000020;
    private const uint NimAdd = 0x00000000;
    private const uint NimModify = 0x00000001;
    private const uint NimDelete = 0x00000002;
    private const uint NimSetVersion = 0x00000004;

    // Explorer keeps the pinned or overflow choice per GUID. Without NIF_GUID it keys the icon by the
    // executable path, which changes with every Store update (#1344). Debug builds have their own GUID
    // so they never take over the pin of the installed app.
#if DEBUG
    private static readonly Guid TrayIconGuid = new("FB60E84F-4F74-4F3C-A8FF-35AB99528145");
#else
    private static readonly Guid TrayIconGuid = new("6E1330D0-22D5-4F0B-A3BF-C9B2AE536F77");
#endif
    private const int MaximumCreateRetryCount = 5;
    private static readonly TimeSpan CreateRetryDelay = TimeSpan.FromSeconds(5);

    private readonly DispatcherQueue _dispatcherQueue;
    private readonly string _iconPath;
    private readonly string? _unreadIconPath;
    private readonly Func<IReadOnlyList<NativeTrayMenuItem>> _menuFactory;
    private readonly Func<Task> _primaryAction;
    private readonly Func<Task> _doubleClickAction;
    private readonly Action? _leftInteractionStarted;
    private readonly uint _taskbarRestartMessageId;
    private readonly NativeTrayIconWindow _iconWindow;
    private CancellationTokenSource? _pendingLeftClick;
    private long _ignoreButtonUpUntil;

    private nint _iconHandle;
    private nint _unreadIconHandle;
    private bool _unreadIconLoadFailed;
    private bool _isUnreadIndicatorVisible;
    private string _toolTipText;
    private bool _isDisposed;
    private bool _isVisible;
    private bool _notifyIconCreated;
    private bool _usesGuid = true;
    private bool _isCreateRetryPending;
    private int _createRetryCount;
    private int _activeHotKeyId;
    private HotKeyGesture? _activeHotKey;

    public NativeTrayIcon(
        DispatcherQueue dispatcherQueue,
        string iconPath,
        string toolTipText,
        Func<IReadOnlyList<NativeTrayMenuItem>> menuFactory,
        Func<Task> primaryAction,
        Func<Task> doubleClickAction,
        Action? leftInteractionStarted = null,
        string? unreadIconPath = null)
    {
        _dispatcherQueue = dispatcherQueue;
        _iconPath = iconPath;
        _unreadIconPath = unreadIconPath;
        _toolTipText = toolTipText;
        _menuFactory = menuFactory;
        _primaryAction = primaryAction;
        _doubleClickAction = doubleClickAction;
        _leftInteractionStarted = leftInteractionStarted;
        _taskbarRestartMessageId = RegisterWindowMessageW("TaskbarCreated");
        _iconWindow = new NativeTrayIconWindow(this);
    }

    public Guid Id { get; } = TrayIconGuid;

    public event EventHandler? TaskbarRecreated;

    public string ToolTipText
    {
        get => _toolTipText;
        set
        {
            if (_toolTipText == value)
                return;

            _toolTipText = value;
            CreateOrModifyNotifyIcon();
        }
    }

    public void Create() => Show();

    public NativeTrayIcon Show()
    {
        if (_isDisposed)
            return this;

        IsVisible = true;
        return this;
    }

    public NativeTrayIcon Hide()
    {
        IsVisible = false;
        return this;
    }

    public bool TrySetHotKey(HotKeyGesture? gesture)
    {
        if (_isDisposed)
            return false;

        var normalized = gesture?.Normalize();
        if (normalized == _activeHotKey)
            return true;

        if (normalized is null)
        {
            UnregisterActiveHotKey();
            return true;
        }

        if (normalized.Value.Modifiers.HasFlag(ModifierKeys.Command) ||
            !normalized.Value.IsValid ||
            !Enum.TryParse(normalized.Value.Key, true, out VirtualKey key) ||
            key is VirtualKey.None or VirtualKey.F12)
        {
            return false;
        }

        var candidateId = _activeHotKeyId == PrimaryHotKeyId ? SecondaryHotKeyId : PrimaryHotKeyId;
        var nativeModifiers = ToNativeModifiers(normalized.Value.Modifiers) | ModNoRepeat;
        if (!RegisterHotKey(_iconWindow.WindowHandle, candidateId, nativeModifiers, (uint)key))
            return false;

        if (_activeHotKeyId != 0)
            UnregisterHotKey(_iconWindow.WindowHandle, _activeHotKeyId);

        _activeHotKeyId = candidateId;
        _activeHotKey = normalized;
        return true;
    }

    public bool TryGetIconRect(out Windows.Graphics.RectInt32 rect)
    {
        rect = default;
        if (_isDisposed || !_notifyIconCreated)
            return false;

        var identifier = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = _iconWindow.WindowHandle,
            uID = MenuCommandOpen,
            guidItem = _usesGuid ? Id : Guid.Empty
        };

        if (Shell_NotifyIconGetRect(ref identifier, out var nativeRect) != 0)
            return false;

        rect = new Windows.Graphics.RectInt32(
            nativeRect.Left,
            nativeRect.Top,
            nativeRect.Right - nativeRect.Left,
            nativeRect.Bottom - nativeRect.Top);
        return rect.Width > 0 && rect.Height > 0;
    }

    public void SetUnreadIndicator(bool isVisible)
    {
        if (_isDisposed || _isUnreadIndicatorVisible == isVisible)
            return;

        var previousHandle = _notifyIconCreated ? ActiveIconHandleOrZero() : nint.Zero;
        _isUnreadIndicatorVisible = isVisible;

        if (!_notifyIconCreated || ActiveIconHandleOrZero() == previousHandle)
            return;

        CreateOrModifyNotifyIcon();
    }

    public void ShowNotification(string title, string message)
    {
        if (_isDisposed || !_notifyIconCreated || string.IsNullOrWhiteSpace(message))
            return;

        var data = CreateNotifyIconData();
        data.uFlags = NifInfo | (_usesGuid ? NifGuid : 0);
        data.szInfoTitle = title ?? string.Empty;
        data.szInfo = message;

        if (!Shell_NotifyIconW(NimModify, ref data))
            Log.Warning("Failed to show tray notification. LastError: {LastError}", Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;

        _isDisposed = true;
        CancelPendingLeftClick();
        UnregisterActiveHotKey();
        Hide();
        _iconWindow.Dispose();
        DestroyIconHandle();
    }

    private bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value)
                return;

            _isVisible = value;

            if (value)
                CreateOrModifyNotifyIcon();
            else
                DeleteNotifyIcon();
        }
    }

    /// <summary>Every add and modify reads this, so re-adding the icon after Explorer restarts keeps the indicator.</summary>
    private nint IconHandle
    {
        get
        {
            if (_isUnreadIndicatorVisible)
            {
                var unreadHandle = UnreadIconHandle;
                if (unreadHandle != nint.Zero)
                    return unreadHandle;
            }

            return BaseIconHandle;
        }
    }

    private nint BaseIconHandle
    {
        get
        {
            if (_iconHandle != nint.Zero)
                return _iconHandle;

            _iconHandle = LoadImageW(nint.Zero, _iconPath, ImageIcon, 0, 0, LoadFromFile);
            if (_iconHandle == nint.Zero)
                throw CreateWin32Exception($"Failed to load tray icon from '{_iconPath}'.");

            return _iconHandle;
        }
    }

    private nint UnreadIconHandle
    {
        get
        {
            if (_unreadIconHandle != nint.Zero || _unreadIconLoadFailed || string.IsNullOrEmpty(_unreadIconPath))
                return _unreadIconHandle;

            _unreadIconHandle = LoadImageW(nint.Zero, _unreadIconPath, ImageIcon, 0, 0, LoadFromFile);
            if (_unreadIconHandle == nint.Zero)
            {
                _unreadIconLoadFailed = true;
                Log.Warning("Failed to load the unread tray icon from {IconPath}. LastError: {LastError}. Using the base icon.",
                    _unreadIconPath,
                    Marshal.GetLastWin32Error());
            }

            return _unreadIconHandle;
        }
    }

    private nint ActiveIconHandleOrZero()
    {
        try
        {
            return IconHandle;
        }
        catch (InvalidOperationException)
        {
            return nint.Zero;
        }
    }

    /// <summary>
    /// Adds or updates the notification area icon. This runs during startup and from the
    /// TaskbarCreated window message, so it never throws: Shell_NotifyIcon fails with
    /// ERROR_TIMEOUT (1460) while Explorer is busy or restarting. A failed add is retried
    /// after a delay, and Explorer's TaskbarCreated broadcast re-adds the icon as well.
    /// </summary>
    private void CreateOrModifyNotifyIcon()
    {
        if (!IsVisible || _isDisposed)
            return;

        NOTIFYICONDATAW notifyIconData;
        try
        {
            notifyIconData = CreateNotifyIconData();
        }
        catch (InvalidOperationException ex)
        {
            // The icon file could not be loaded. Retrying cannot fix a broken package.
            Log.Error(ex, "Native tray icon could not be created.");
            return;
        }

        if (!_notifyIconCreated)
        {
            if (!TryAddNotifyIcon(ref notifyIconData))
            {
                ScheduleCreateRetry();
                return;
            }

            _createRetryCount = 0;
            _notifyIconCreated = true;
            notifyIconData.uTimeoutOrVersion = NotifyIconVersion4;

            if (!Shell_NotifyIconW(NimSetVersion, ref notifyIconData))
            {
                Log.Warning("Shell_NotifyIcon version setup failed. LastError: {LastError}, Hwnd: {Hwnd}",
                    Marshal.GetLastWin32Error(),
                    _iconWindow.WindowHandle);
            }

            Log.Information("Native tray icon created. Hwnd: {Hwnd}, IconHandle: {IconHandle}, UsesGuid: {UsesGuid}",
                _iconWindow.WindowHandle,
                _iconHandle,
                _usesGuid);

            return;
        }

        if (!Shell_NotifyIconW(NimModify, ref notifyIconData))
        {
            // The icon is gone, typically because Explorer restarted. Add it again later.
            Log.Warning("Failed to modify native tray icon. LastError: {LastError}", Marshal.GetLastWin32Error());
            _notifyIconCreated = false;
            ScheduleCreateRetry();
        }
    }

    /// <summary>
    /// Adds the icon with its GUID first. Explorer refuses a GUID it has recorded for another
    /// executable path, and that must not hide the icon, so a refused GUID add removes any icon
    /// left under the GUID and adds the icon once more without it.
    /// </summary>
    private bool TryAddNotifyIcon(ref NOTIFYICONDATAW notifyIconData)
    {
        _usesGuid = true;
        notifyIconData = CreateNotifyIconData();
        DeleteStaleNotifyIcons(notifyIconData);

        if (Shell_NotifyIconW(NimAdd, ref notifyIconData))
            return true;

        var guidError = Marshal.GetLastWin32Error();
        Shell_NotifyIconW(NimDelete, ref notifyIconData);

        _usesGuid = false;
        notifyIconData = CreateNotifyIconData();

        if (Shell_NotifyIconW(NimAdd, ref notifyIconData))
        {
            Log.Warning("Native tray icon was added without its GUID, so Explorer cannot keep its pinned state across updates. GuidAddError: {LastError}",
                guidError);
            return true;
        }

        Log.Warning("Failed to add native tray icon. GuidAddError: {GuidError}, LastError: {LastError}, Attempt: {Attempt}",
            guidError,
            Marshal.GetLastWin32Error(),
            _createRetryCount + 1);
        _usesGuid = true;
        return false;
    }

    private static void DeleteStaleNotifyIcons(NOTIFYICONDATAW guidNotifyIconData)
    {
        var byGuid = guidNotifyIconData;
        Shell_NotifyIconW(NimDelete, ref byGuid);

        var byWindow = guidNotifyIconData;
        byWindow.uFlags &= ~NifGuid;
        byWindow.guidItem = Guid.Empty;
        Shell_NotifyIconW(NimDelete, ref byWindow);
    }

    private void ScheduleCreateRetry()
    {
        if (_isDisposed || _isCreateRetryPending || _createRetryCount >= MaximumCreateRetryCount)
            return;

        _isCreateRetryPending = true;
        _createRetryCount++;
        _ = RetryCreateAfterDelayAsync();
    }

    private async Task RetryCreateAfterDelayAsync()
    {
        await Task.Delay(CreateRetryDelay).ConfigureAwait(false);

        var enqueued = _dispatcherQueue.TryEnqueue(() =>
        {
            _isCreateRetryPending = false;
            CreateOrModifyNotifyIcon();
        });

        if (!enqueued)
            Log.Warning("Native tray icon retry was skipped because the UI dispatcher is shutting down.");
    }

    private void DeleteNotifyIcon()
    {
        if (!_notifyIconCreated)
            return;

        _notifyIconCreated = false;
        var notifyIconData = CreateNotifyIconData();

        if (!Shell_NotifyIconW(NimDelete, ref notifyIconData))
        {
            Log.Warning("Failed to delete native tray icon. LastError: {LastError}, Hwnd: {Hwnd}",
                Marshal.GetLastWin32Error(),
                _iconWindow.WindowHandle);
        }
    }

    private NOTIFYICONDATAW CreateNotifyIconData()
    {
        return new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _iconWindow.WindowHandle,
            uID = MenuCommandOpen,
            uFlags = NifMessage | NifIcon | NifTip | NifShowTip | (_usesGuid ? NifGuid : 0),
            uCallbackMessage = TrayCallbackMessage,
            hIcon = IconHandle,
            szTip = _toolTipText ?? string.Empty,
            guidItem = _usesGuid ? Id : Guid.Empty
        };
    }

    private void ShowContextMenu()
    {
        if (!GetCursorPos(out var point))
            return;

        var menuHandle = CreatePopupMenu();
        if (menuHandle == nint.Zero)
            return;

        try
        {
            var menuItems = _menuFactory();
            var commandMap = new Dictionary<uint, Func<Task>>();
            var commandId = MenuCommandOpen;

            foreach (var menuItem in menuItems)
            {
                if (menuItem.IsSeparator)
                {
                    AppendMenuW(menuHandle, MfSeparator, 0, null);
                    continue;
                }

                var flags = MfString | MfByCommand;
                if (!menuItem.IsEnabled)
                    flags |= MfDisabled | MfGray;

                AppendMenuW(menuHandle, flags, commandId, menuItem.Text);

                if (menuItem.IsDefault)
                    SetMenuDefaultItem(menuHandle, commandId, false);

                if (menuItem.IsEnabled)
                    commandMap[commandId] = menuItem.Action;

                commandId++;
            }

            SetForegroundWindow(_iconWindow.WindowHandle);

            var menuFlags = TpmReturnCmd |
                            (GetSystemMetricsForDpi(SmMenuDropAlignment, GetDpiForWindow(_iconWindow.WindowHandle)) != 0
                                ? TpmRightAlign
                                : TpmLeftButton);

            var selectedCommandId = TrackPopupMenuEx(
                menuHandle,
                menuFlags,
                point.X,
                point.Y,
                _iconWindow.WindowHandle,
                nint.Zero);

            if (selectedCommandId != 0 && commandMap.TryGetValue((uint)selectedCommandId, out var action))
                InvokeAction(action);
        }
        finally
        {
            DestroyMenu(menuHandle);
        }
    }

    private void OnLeftClicked()
    {
        if (Environment.TickCount64 <= _ignoreButtonUpUntil)
        {
            _ignoreButtonUpUntil = 0;
            return;
        }

        CancelPendingLeftClick();
        var cancellationTokenSource = new CancellationTokenSource();
        _pendingLeftClick = cancellationTokenSource;
        _ = InvokePrimaryActionAfterDoubleClickWindowAsync(cancellationTokenSource);
    }

    private async Task InvokePrimaryActionAfterDoubleClickWindowAsync(CancellationTokenSource cancellationTokenSource)
    {
        try
        {
            await Task.Delay((int)Math.Min(GetDoubleClickTime(), MaximumSingleClickDelayMilliseconds), cancellationTokenSource.Token);
            InvokeAction(_primaryAction);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Interlocked.CompareExchange(ref _pendingLeftClick, null, cancellationTokenSource);
            cancellationTokenSource.Dispose();
        }
    }

    private void CancelPendingLeftClick()
    {
        var pendingLeftClick = Interlocked.Exchange(ref _pendingLeftClick, null);
        pendingLeftClick?.Cancel();
    }

    private void NotifyLeftInteractionStarted()
    {
        try
        {
            _leftInteractionStarted?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Native tray icon interaction notification failed.");
        }
    }

    private void InvokeAction(Func<Task> action)
    {
        _dispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Native tray icon action failed.");
            }
        });
    }

    private nint WindowProc(nint windowHandle, uint message, nuint wParam, nint lParam)
    {
        switch (message)
        {
            case TrayCallbackMessage:
                switch (GetLowWord(lParam))
                {
                    // Pressing the icon activates the taskbar, which hides an open companion through its
                    // focus check before the button is released. Announcing the interaction here keeps it
                    // open, so the click that follows closes it instead of opening it again.
                    case WmLButtonDown:
                        NotifyLeftInteractionStarted();
                        break;
                    case WmLButtonUp:
                        NotifyLeftInteractionStarted();
                        SetForegroundWindow(windowHandle);
                        OnLeftClicked();
                        break;
                    case WmLButtonDoubleClick:
                        NotifyLeftInteractionStarted();
                        CancelPendingLeftClick();
                        _ignoreButtonUpUntil = Environment.TickCount64 + GetDoubleClickTime();
                        InvokeAction(_doubleClickAction);
                        break;
                    case NinKeySelect:
                        NotifyLeftInteractionStarted();
                        InvokeAction(_primaryAction);
                        break;
                    case WmRButtonUp:
                    case WmContextMenu:
                        ShowContextMenu();
                        break;
                }

                break;
            case WmDestroy:
                UnregisterActiveHotKey();
                DeleteNotifyIcon();
                break;
            case WmHotKey when unchecked((int)wParam) == _activeHotKeyId:
                InvokeAction(_primaryAction);
                break;
            default:
                if (message == _taskbarRestartMessageId)
                {
                    // A new Explorer instance gets a fresh set of add attempts.
                    _createRetryCount = 0;
                    DeleteNotifyIcon();
                    CreateOrModifyNotifyIcon();
                    TaskbarRecreated?.Invoke(this, EventArgs.Empty);
                    break;
                }

                return DefWindowProcW(windowHandle, message, wParam, lParam);
        }

        return nint.Zero;
    }

    private void DestroyIconHandle()
    {
        if (_iconHandle != nint.Zero)
        {
            DestroyIcon(_iconHandle);
            _iconHandle = nint.Zero;
        }

        if (_unreadIconHandle != nint.Zero)
        {
            DestroyIcon(_unreadIconHandle);
            _unreadIconHandle = nint.Zero;
        }
    }

    private void UnregisterActiveHotKey()
    {
        if (_activeHotKeyId != 0)
            UnregisterHotKey(_iconWindow.WindowHandle, _activeHotKeyId);

        _activeHotKeyId = 0;
        _activeHotKey = null;
    }

    private static uint ToNativeModifiers(ModifierKeys modifiers)
    {
        var result = 0u;
        if (modifiers.HasFlag(ModifierKeys.Alt))
            result |= ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Control))
            result |= ModControl;
        if (modifiers.HasFlag(ModifierKeys.Shift))
            result |= ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows))
            result |= ModWindows;
        return result;
    }

    private static uint GetLowWord(nint value) => (uint)((long)value & 0xFFFF);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    private static InvalidOperationException CreateWin32Exception(string message)
    {
        var lastError = Marshal.GetLastWin32Error();
        return new InvalidOperationException($"{message} LastError: {lastError}");
    }

    internal sealed record NativeTrayMenuItem(
        string Text,
        Func<Task> Action,
        bool IsSeparator = false,
        bool IsDefault = false,
        bool IsEnabled = true)
    {
        public static NativeTrayMenuItem Separator() => new(string.Empty, () => Task.CompletedTask, IsSeparator: true);
    }

    private sealed partial class NativeTrayIconWindow : IDisposable
    {
        private const int ErrorClassAlreadyExists = 1410;

        /// <summary>
        /// A window class cannot be re-registered under the same name, so the class is
        /// registered once for the process and deliberately never unregistered. Its native
        /// procedure pointer therefore has to reference a delegate that lives just as long:
        /// an instance-owned delegate would be collected together with the owning icon and
        /// leave the registration pointing at a freed stub.
        /// </summary>
        private static readonly WindowProcDelegate SharedWindowProcedure = StaticWindowProc;
        private static readonly string ClassName = $"WinoMail.NativeTrayIconWindow.{TrayIconGuid}";
        private static readonly ConcurrentDictionary<nint, NativeTrayIcon> OwnersByWindowHandle = new();
        private static readonly object RegistrationLock = new();
        private static bool _isClassRegistered;

        internal NativeTrayIconWindow(NativeTrayIcon trayIcon)
        {
            EnsureWindowClassRegistered();

            WindowHandle = CreateWindowExW(
                0,
                ClassName,
                string.Empty,
                0,
                0,
                0,
                1,
                1,
                nint.Zero,
                nint.Zero,
                GetModuleHandleW(null),
                nint.Zero);

            if (WindowHandle == nint.Zero)
                throw CreateWin32Exception("Failed to create native tray icon message window.");

            // Messages raised while the window is being created reach the shared procedure
            // before this registration and fall through to DefWindowProc, which is what the
            // per-instance procedure did with them as well.
            OwnersByWindowHandle[WindowHandle] = trayIcon;
        }

        internal nint WindowHandle { get; private set; }

        public void Dispose()
        {
            if (WindowHandle == nint.Zero)
                return;

            // WM_DESTROY is dispatched synchronously and still needs to reach the owner,
            // so the lookup entry is only dropped once the window is gone.
            DestroyWindow(WindowHandle);
            OwnersByWindowHandle.TryRemove(WindowHandle, out _);
            WindowHandle = nint.Zero;
        }

        private static void EnsureWindowClassRegistered()
        {
            lock (RegistrationLock)
            {
                if (_isClassRegistered)
                    return;

                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    style = CsDblClks,
                    lpfnWndProc = SharedWindowProcedure,
                    hInstance = GetModuleHandleW(null),
                    lpszClassName = ClassName
                };

                if (RegisterClassExW(ref windowClass) == 0 &&
                    Marshal.GetLastWin32Error() != ErrorClassAlreadyExists)
                {
                    throw CreateWin32Exception("Failed to register native tray icon window class.");
                }

                _isClassRegistered = true;
            }
        }

        private static nint StaticWindowProc(nint windowHandle, uint message, nuint wParam, nint lParam)
        {
            try
            {
                return OwnersByWindowHandle.TryGetValue(windowHandle, out var trayIcon)
                    ? trayIcon.WindowProc(windowHandle, message, wParam, lParam)
                    : DefWindowProcW(windowHandle, message, wParam, lParam);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Native tray icon window procedure failed.");
                return DefWindowProcW(windowHandle, message, wParam, lParam);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public WindowProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszMenuName;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string lpszClassName;
        public nint hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint WindowProcDelegate(nint windowHandle, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(
        int exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parentHandle,
        nint menuHandle,
        nint instanceHandle,
        nint parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(nint windowHandle);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProcW(nint windowHandle, uint message, nuint wParam, nint lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandleW(string? moduleName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint message, ref NOTIFYICONDATAW notifyIconData);

    [DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out RECT iconLocation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImageW(
        nint instanceHandle,
        string name,
        int imageType,
        int desiredWidth,
        int desiredHeight,
        int loadFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint iconHandle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenuW(nint menuHandle, uint flags, uint itemId, string? newItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyMenu(nint menuHandle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetMenuDefaultItem(nint menuHandle, uint itemId, bool byPosition);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int TrackPopupMenuEx(
        nint menuHandle,
        uint flags,
        int x,
        int y,
        nint windowHandle,
        nint reserved);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(nint windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetDpiForWindow(nint windowHandle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string message);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint windowHandle, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(nint windowHandle, int id);
}
