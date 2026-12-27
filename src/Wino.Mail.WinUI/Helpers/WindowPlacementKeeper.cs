using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Serilog;
using Windows.Storage;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// Remembers the monitor, position, size and maximized state of a window and opens it there again.
/// </summary>
/// <remarks>
/// <para>
/// The placement is written shortly after every change, not when the window closes: "End task", a crash and a Windows
/// restart never close it. It is kept once per set of connected monitors, so a docked and an undocked laptop each get
/// their own position back, and it names the monitor itself, because its coordinates and number can change.
/// </para>
/// <para>
/// AppWindow.PersistedStateId and Window.PlacementId do the same in the Windows App SDK, but they are experimental in
/// every release up to 2.7.2 and missing from the stable packages.
/// </para>
/// </remarks>
internal sealed partial class WindowPlacementKeeper
{
    private const string ContainerName = "WindowPlacement";

    // The distance from the top of a window to a point in its title bar, and how much of that row must be on screen.
    private const int TitleBarProbe = 16;
    private const int MinimumVisibleTitleBar = 120;

    private readonly string _id;
    private readonly nint _window;
    private readonly AppWindow _appWindow;
    private readonly DispatcherQueueTimer _saveTimer;
    private string? _lastWritten;
    private bool _opensMaximized;

    /// <summary>Moves the window, which is not visible yet, to its saved place and keeps the saved place current from then on.</summary>
    public WindowPlacementKeeper(Window window, string id)
    {
        _id = id;
        _appWindow = window.AppWindow;
        _window = Microsoft.UI.Win32Interop.GetWindowFromWindowId(_appWindow.Id);

        _saveTimer = window.DispatcherQueue.CreateTimer();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(250);
        _saveTimer.IsRepeating = false;
        _saveTimer.Tick += (_, _) => Save();

        Restore();

        _appWindow.Changed += AppWindowChanged;
        _appWindow.Closing += AppWindowClosing;
        window.Closed += WindowClosed;
    }

    /// <summary>Shows the window maximized when it was closed maximized. Only the first call does something.</summary>
    public void ShowFirstTime()
    {
        if (!_opensMaximized) return;

        _opensMaximized = false;
        ShowWindow(_window, SwShowMaximized);
    }

    private void AppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange && !args.DidSizeChange && !args.DidPresenterChange && !args.DidVisibilityChange) return;

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void AppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args) => Save();

    [DynamicWindowsRuntimeCast(typeof(Window))]
    private void WindowClosed(object sender, WindowEventArgs args)
    {
        ((Window)sender).Closed -= WindowClosed;
        _saveTimer.Stop();
        _appWindow.Changed -= AppWindowChanged;
        _appWindow.Closing -= AppWindowClosing;
    }

    private void Save()
    {
        try
        {
            // A minimized or hidden window keeps the place it had on screen.
            if (!IsWindowVisible(_window) || IsIconic(_window) || _appWindow.Presenter.Kind != AppWindowPresenterKind.Overlapped) return;

            var displays = GetDisplays();
            var handle = MonitorFromWindow(_window, MonitorDefaultToNearest);
            if (displays.FirstOrDefault(display => display.Handle == handle) is not { } display) return;

            // The rectangle on screen, and not the normal position, because a snapped window's normal position is where it was before the snap.
            if (!GetWindowRect(_window, out var bounds)) return;

            var isMaximized = IsZoomed(_window);
            if (isMaximized)
            {
                var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
                if (!GetWindowPlacement(_window, ref placement)) return;

                // Workspace coordinates start at the work area, which a taskbar at the top or left moves.
                bounds = placement.NormalPosition.Offset(display.Work.Left - display.Bounds.Left, display.Work.Top - display.Bounds.Top);
            }

            var record = new SavedPlacement(display.Id, display.Bounds, display.Dpi, bounds, isMaximized).ToString();
            var key = GetDisplaySetKey(displays);
            if (_lastWritten == key + record) return;

            var values = GetValues();
            values[key] = record;
            values[_id] = record;
            _lastWritten = key + record;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not save the placement of window {Id}", _id);
        }
    }

    private void Restore()
    {
        try
        {
            var displays = GetDisplays();
            if (displays.Count == 0) return;

            var values = GetValues();
            var saved = SavedPlacement.Parse(values[GetDisplaySetKey(displays)] as string)
                        ?? SavedPlacement.Parse(values[_id] as string)
                        ?? ReadWinUIExPlacement(displays);
            if (saved is null) return;

            var (target, bounds) = Resolve(saved, displays);

            // Entering a monitor with another scale resizes the window, so the bounds are applied again once it is there.
            SetBounds(bounds);
            if (GetWindowRect(_window, out var actual) && actual != bounds) SetBounds(bounds);

            _opensMaximized = saved.IsMaximized;
            Log.Information("Window {Id} opens at {Bounds} on {Display} (maximized: {Maximized}, {Count} displays)", _id, bounds, target.Id, saved.IsMaximized, displays.Count);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not restore the placement of window {Id}", _id);
        }
    }

    private void SetBounds(PixelRect bounds)
        => SetWindowPos(_window, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);

    /// <summary>The monitor a saved window belongs on now, and its bounds there.</summary>
    internal static (Display Target, PixelRect Bounds) Resolve(SavedPlacement saved, IReadOnlyList<Display> displays)
    {
        var target = displays.FirstOrDefault(display => display.Id == saved.DisplayId);
        if (target is not null && !saved.IsMaximized && target.Bounds == saved.DisplayBounds && target.Dpi == saved.Dpi && IsReachable(saved.Bounds, displays))
            return (target, saved.Bounds);

        target ??= displays.OrderByDescending(display => display.Bounds.OverlapWith(saved.Bounds)).ThenByDescending(static display => display.IsPrimary).First();

        var scale = (double)target.Dpi / saved.Dpi;
        var left = target.Bounds.Left + (int)Math.Round((saved.Bounds.Left - saved.DisplayBounds.Left) * scale);
        var top = target.Bounds.Top + (int)Math.Round((saved.Bounds.Top - saved.DisplayBounds.Top) * scale);
        var width = Math.Min((int)Math.Round(saved.Bounds.Width * scale), target.Work.Width);
        var height = Math.Min((int)Math.Round(saved.Bounds.Height * scale), target.Work.Height);
        left = Math.Clamp(left, target.Work.Left, target.Work.Right - width);
        top = Math.Clamp(top, target.Work.Top, target.Work.Bottom - height);
        return (target, new PixelRect(left, top, left + width, top + height));
    }

    /// <summary>Whether enough of the title bar is on screen to drag the window.</summary>
    private static bool IsReachable(PixelRect window, IReadOnlyList<Display> displays)
    {
        var titleBar = new PixelRect(window.Left, window.Top + TitleBarProbe, window.Right, window.Top + TitleBarProbe + 1);
        return displays.Sum(display => titleBar.OverlapWith(display.Work)) >= Math.Min(MinimumVisibleTitleBar, titleBar.Width);
    }

    private static Windows.Foundation.Collections.IPropertySet GetValues()
        => ApplicationData.Current.LocalSettings.CreateContainer(ContainerName, ApplicationDataCreateDisposition.Always).Values;

    private string GetDisplaySetKey(IReadOnlyList<Display> displays)
    {
        var ids = string.Join('\n', displays.Select(static display => display.Id).Order(StringComparer.Ordinal));
        return $"{_id}_{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ids)).AsSpan(0, 8))}";
    }

    /// <summary>
    /// The placement that Wino 2.2.25 and earlier saved through WinUIEx, so an update does not move the window: the
    /// display count, then a name and four doubles per display, then a WINDOWPLACEMENT.
    /// </summary>
    private SavedPlacement? ReadWinUIExPlacement(IReadOnlyList<Display> displays)
    {
        if (!ApplicationData.Current.LocalSettings.Containers.TryGetValue("WinUIEx", out var container) ||
            container.Values["WindowPersistance_" + _id] is not string encoded)
        {
            return null;
        }

        using var reader = new BinaryReader(new MemoryStream(Convert.FromBase64String(encoded)));
        for (var remaining = reader.ReadInt32(); remaining > 0; remaining--)
        {
            reader.ReadString();
            reader.ReadBytes(4 * sizeof(double));
        }

        var placement = MemoryMarshal.Read<WindowPlacement>(reader.ReadBytes(Marshal.SizeOf<WindowPlacement>()));
        if (placement.NormalPosition.Width <= 0 || placement.NormalPosition.Height <= 0) return null;

        var bounds = placement.NormalPosition;
        var display = displays.OrderByDescending(candidate => candidate.Bounds.OverlapWith(bounds)).ThenByDescending(static candidate => candidate.IsPrimary).First();
        return new SavedPlacement(display.Id, display.Bounds, display.Dpi, bounds, placement.ShowCommand == SwShowMaximized);
    }

    private static unsafe List<Display> GetDisplays()
    {
        var handles = new List<nint>();
        var state = GCHandle.Alloc(handles);
        try
        {
            EnumDisplayMonitors(0, 0, &AddMonitor, GCHandle.ToIntPtr(state));
        }
        finally
        {
            state.Free();
        }

        var displays = new List<Display>(handles.Count);
        foreach (var handle in handles)
        {
            var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
            if (!GetMonitorInfoW(handle, ref info)) continue;

            var id = new string(info.DeviceName);
            var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
            if (EnumDisplayDevicesW(id, 0, ref device, EddGetDeviceInterfaceName) && device.DeviceId[0] != '\0')
                id = new string(device.DeviceId);

            var dpi = GetDpiForMonitor(handle, 0, out var dpiX, out _) == 0 ? dpiX : 96;
            displays.Add(new Display(handle, id, info.Bounds, info.Work, dpi, (info.Flags & 1) != 0));
        }

        return displays;
    }

    [UnmanagedCallersOnly]
    private static int AddMonitor(nint monitor, nint deviceContext, nint bounds, nint state)
    {
        ((List<nint>)GCHandle.FromIntPtr(state).Target!).Add(monitor);
        return 1;
    }

    internal sealed record Display(nint Handle, string Id, PixelRect Bounds, PixelRect Work, uint Dpi, bool IsPrimary);

    internal sealed record SavedPlacement(string DisplayId, PixelRect DisplayBounds, uint Dpi, PixelRect Bounds, bool IsMaximized)
    {
        public override string ToString()
            => string.Join('|', "1", DisplayId, DisplayBounds, Dpi.ToString(CultureInfo.InvariantCulture), Bounds, IsMaximized ? "maximized" : "normal");

        public static SavedPlacement? Parse(string? record)
            => record?.Split('|') is ["1", var id, var displayBounds, var dpi, var bounds, var state] &&
               PixelRect.TryParse(displayBounds, out var parsedDisplayBounds) &&
               uint.TryParse(dpi, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedDpi) && parsedDpi > 0 &&
               PixelRect.TryParse(bounds, out var parsedBounds)
                ? new SavedPlacement(id, parsedDisplayBounds, parsedDpi, parsedBounds, state == "maximized")
                : null;
    }

    /// <summary>The Win32 RECT.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
    {
        public int Width => Right - Left;
        public int Height => Bottom - Top;

        public PixelRect Offset(int x, int y) => new(Left + x, Top + y, Right + x, Bottom + y);

        public long OverlapWith(PixelRect other)
            => Math.Max(0L, Math.Min(Right, other.Right) - Math.Max(Left, other.Left)) *
               Math.Max(0L, Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top));

        public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Left},{Top},{Right},{Bottom}");

        public static bool TryParse(string text, out PixelRect rect)
        {
            rect = default;
            var parts = text.Split(',');
            Span<int> values = stackalloc int[4];
            if (parts.Length != values.Length) return false;

            for (var index = 0; index < values.Length; index++)
            {
                if (!int.TryParse(parts[index], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[index])) return false;
            }

            rect = new PixelRect(values[0], values[1], values[2], values[3]);
            return rect.Width > 0 && rect.Height > 0;
        }
    }

    /// <summary>The Win32 WINDOWPLACEMENT.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public int MinPositionX;
        public int MinPositionY;
        public int MaxPositionX;
        public int MaxPositionY;
        public PixelRect NormalPosition;
    }

    /// <summary>The Win32 MONITORINFOEXW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct MonitorInfo
    {
        public uint Size;
        public PixelRect Bounds;
        public PixelRect Work;
        public uint Flags;
        public fixed char DeviceName[32];
    }

    /// <summary>The Win32 DISPLAY_DEVICEW.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DisplayDevice
    {
        public uint Size;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceId[128];
        public fixed char DeviceKey[128];
    }

    private const int SwShowMaximized = 3;
    private const uint MonitorDefaultToNearest = 2;
    private const uint EddGetDeviceInterfaceName = 1;
    private const uint SwpNoZOrder = 0x4;
    private const uint SwpNoActivate = 0x10;
    private const uint SwpNoOwnerZOrder = 0x200;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplayMonitors(nint deviceContext, nint clip, delegate* unmanaged<nint, nint, nint, nint, int> callback, nint state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevicesW(string device, uint index, ref DisplayDevice result, uint flags);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window, out PixelRect rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint window, ref WindowPlacement placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsZoomed(nint window);
}
