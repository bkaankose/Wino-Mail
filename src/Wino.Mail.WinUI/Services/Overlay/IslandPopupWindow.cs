using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.Graphics;

namespace Wino.Mail.WinUI.Services.Overlay;

/// <summary>
/// A topmost, borderless and transparent Win32 popup that hosts XAML through a <see cref="DesktopWindowXamlSource"/>.
/// The Wino Assistant bubble and the command palette show and hide through it. It raises <see cref="Deactivated"/>
/// when the foreground moves to a window that is not the popup or one of its own popups.
/// </summary>
internal sealed partial class IslandPopupWindow : IDisposable
{
    private const uint WsPopup = 0x80000000;
    private const uint WsExNoRedirectionBitmap = 0x00200000;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExToolWindow = 0x00000080;
    private const int SwHide = 0;
    private const int SwShow = 5;
    private const int SwShowNoActivate = 4;
    private const uint SwpNoActivate = 0x0010;
    private const uint WmActivate = 0x0006;
    private const uint WmActivateApp = 0x001C;
    private const int WaInactive = 0;
    private const uint GaRootOwner = 3;
    private const int ErrorClassAlreadyExists = 1410;
    private const int DeactivationCheckDelayMilliseconds = 50;
    private const int DeactivationCheckAttempts = 3;

    private static readonly string WindowClassName = $"WinoMail.IslandPopup.{Guid.NewGuid():N}";
    private static readonly ConcurrentDictionary<nint, IslandPopupWindow> Popups = new();
    private static readonly object RegistrationLock = new();
    private static bool _registered;

    private readonly FrameworkElement _root;
    private readonly DispatcherQueue _dispatcher;
    private readonly string _purpose;
    private DesktopWindowXamlSource? _xamlSource;
    private nint _windowHandle;
    private bool _deactivationCheckPending;
    private bool _disposed;

    /// <param name="root">The XAML content. Its <see cref="FrameworkElement.RequestedTheme"/> follows <see cref="ApplyTheme"/>.</param>
    /// <param name="purpose">Names the popup in error messages.</param>
    internal IslandPopupWindow(FrameworkElement root, string purpose)
    {
        _root = root;
        _purpose = purpose;
        _dispatcher = root.DispatcherQueue;

        EnsureWindowClass(purpose);
        _windowHandle = CreateWindowExW(
            WsExToolWindow | WsExNoRedirectionBitmap | WsExTopmost,
            WindowClassName,
            string.Empty,
            WsPopup,
            0,
            0,
            1,
            1,
            nint.Zero,
            nint.Zero,
            GetModuleHandleW(null),
            nint.Zero);

        if (_windowHandle == nint.Zero)
            throw CreateWin32Exception($"Could not create the {purpose} window.");

        Popups[_windowHandle] = this;

        try
        {
            _xamlSource = new DesktopWindowXamlSource();
            _xamlSource.Initialize(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_windowHandle));
            _xamlSource.Content = root;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Raised on the UI thread once the popup has lost the foreground to another window.</summary>
    internal event EventHandler? Deactivated;

    /// <summary>
    /// Sees every message of the popup first. Returning true marks the message handled; the window procedure then
    /// returns zero without the default handling.
    /// </summary>
    internal Func<uint, nuint, nint, bool>? MessageFilter { get; set; }

    internal nint Handle => _windowHandle;

    internal bool IsOpen { get; private set; }

    /// <summary>The island's scale; it reports 1 until the popup has been shown once.</summary>
    internal double RasterizationScale => _xamlSource?.SiteBridge.SiteView.RasterizationScale ?? 1;

    internal void ApplyTheme(ElementTheme theme)
    {
        if (!_disposed)
            _root.RequestedTheme = theme;
    }

    /// <summary>Moves and sizes the popup in physical pixels without activating it.</summary>
    internal void SetBounds(int x, int y, int width, int height)
    {
        if (_disposed || _xamlSource is null)
            return;

        _xamlSource.SiteBridge.MoveAndResize(new RectInt32(0, 0, width, height));
        SetWindowPos(_windowHandle, new nint(-1), x, y, width, height, SwpNoActivate);
    }

    /// <summary>Shows the popup, brings it to the foreground and moves keyboard focus to its first element.</summary>
    internal void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_xamlSource is null)
            return;

        if (!IsOpen)
        {
            ShowWindow(_windowHandle, SwShow);
            _xamlSource.SiteBridge.Show();
            IsOpen = true;
        }

        SetForegroundWindow(_windowHandle);
        _xamlSource.NavigateFocus(new XamlSourceFocusNavigationRequest(XamlSourceFocusNavigationReason.First));
    }

    /// <summary>Shows the popup on top and leaves the foreground and the keyboard focus where they are.</summary>
    internal void ShowWithoutActivation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_xamlSource is null || IsOpen)
            return;

        ShowWindow(_windowHandle, SwShowNoActivate);
        _xamlSource.SiteBridge.Show();
        IsOpen = true;
    }

    /// <summary>
    /// Hides the popup. When it still has the foreground and <paramref name="restoreForeground"/> is given, that window
    /// gets the foreground back, so closing the popup never hands activation to another application.
    /// </summary>
    internal void Hide(nint restoreForeground = 0)
    {
        if (_disposed || !IsOpen)
            return;

        var wasForeground = IsForegroundOwnedByPopup();
        IsOpen = false;
        _xamlSource?.SiteBridge.Hide();
        ShowWindow(_windowHandle, SwHide);

        if (wasForeground && restoreForeground != nint.Zero && IsWindow(restoreForeground))
            SetForegroundWindow(restoreForeground);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        IsOpen = false;
        MessageFilter = null;

        try
        {
            if (_xamlSource is not null)
            {
                _xamlSource.Content = null;
                _xamlSource.Dispose();
                _xamlSource = null;
            }
        }
        finally
        {
            if (_windowHandle != nint.Zero)
            {
                Popups.TryRemove(_windowHandle, out _);
                DestroyWindow(_windowHandle);
                _windowHandle = nint.Zero;
            }
        }
    }

    /// <summary>True when <paramref name="windowHandle"/> belongs to this process.</summary>
    internal static bool IsOwnProcessWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
            return false;

        _ = GetWindowThreadProcessId(windowHandle, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    internal static nint GetForegroundWindowHandle() => GetForegroundWindow();

    private bool IsForegroundOwnedByPopup()
    {
        var foreground = GetForegroundWindow();
        return foreground != nint.Zero && BelongsToPopup(foreground);
    }

    private bool BelongsToPopup(nint windowHandle)
        => windowHandle == _windowHandle ||
           IsChild(_windowHandle, windowHandle) ||
           GetAncestor(windowHandle, GaRootOwner) == _windowHandle;

    private void ScheduleDeactivationCheck(int attempt = 0)
    {
        if (_deactivationCheckPending || _disposed)
            return;

        _deactivationCheckPending = true;
        _dispatcher.TryEnqueue(async () =>
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(DeactivationCheckDelayMilliseconds);
            }
            finally
            {
                _deactivationCheckPending = false;
            }

            if (_disposed || !IsOpen)
                return;

            // Activation passes through no window for a moment while it moves between applications.
            var foreground = GetForegroundWindow();
            if (foreground == nint.Zero)
            {
                if (attempt + 1 < DeactivationCheckAttempts)
                    ScheduleDeactivationCheck(attempt + 1);
                return;
            }

            if (!BelongsToPopup(foreground))
                Deactivated?.Invoke(this, EventArgs.Empty);
        });
    }

    private nint WindowProc(nint windowHandle, uint message, nuint wParam, nint lParam)
    {
        if (MessageFilter is { } filter && filter(message, wParam, lParam))
            return nint.Zero;

        if ((message == WmActivate && ((int)wParam & 0xFFFF) == WaInactive) || (message == WmActivateApp && wParam == 0))
            ScheduleDeactivationCheck();

        return DefWindowProcW(windowHandle, message, wParam, lParam);
    }

    private static unsafe void EnsureWindowClass(string purpose)
    {
        lock (RegistrationLock)
        {
            if (_registered)
                return;

            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&StaticWindowProc,
                hInstance = GetModuleHandleW(null),
                lpszClassName = Marshal.StringToHGlobalUni(WindowClassName)
            };

            try
            {
                if (RegisterClassExW(ref windowClass) == 0 && Marshal.GetLastWin32Error() != ErrorClassAlreadyExists)
                    throw CreateWin32Exception($"Could not register the {purpose} window class.");
            }
            finally
            {
                Marshal.FreeHGlobal(windowClass.lpszClassName);
            }

            _registered = true;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint StaticWindowProc(nint windowHandle, uint message, nuint wParam, nint lParam)
    {
        try
        {
            return Popups.TryGetValue(windowHandle, out var window)
                ? window.WindowProc(windowHandle, message, wParam, lParam)
                : DefWindowProcW(windowHandle, message, wParam, lParam);
        }
        catch
        {
            return DefWindowProcW(windowHandle, message, wParam, lParam);
        }
    }

    private static InvalidOperationException CreateWin32Exception(string message)
        => new($"{message} LastError: {Marshal.GetLastWin32Error()}.");

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public nint lpszMenuName;
        public nint lpszClassName;
        public nint hIconSm;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)]
    private static partial ushort RegisterClassExW(ref WNDCLASSEXW windowClass);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowExW(
        uint exStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        nint parent,
        nint menu,
        nint instance,
        nint parameter);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint windowHandle);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint windowHandle, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint windowHandle, int command);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint windowHandle, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint windowHandle);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint windowHandle, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsChild(nint parentWindowHandle, nint windowHandle);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint windowHandle);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint windowHandle, out uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? moduleName);
}
