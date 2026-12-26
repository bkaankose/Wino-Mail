using Wino.Mail.Controls.Core.VoiceBubble;
using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.Graphics;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models;
using Wino.Mail.Controls.VoiceBubble;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services.Overlay;
using Wino.Mail.WinUI.ThirdParty.DesktopFlyouts;
using Wino.Platform.Windows.Models;

namespace Wino.Mail.WinUI.Services.Voice;

/// <summary>
/// The popup next to the tray icon that hosts the voice bubble, placed the way the companion flyout is placed.
/// The window itself is the shared <see cref="IslandPopupWindow"/>; this class places it and owns the global voice
/// shortcut.
/// </summary>
internal sealed partial class VoiceBubbleHost : IDisposable
{
    private const uint WmHotKey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;
    // Each shortcut alternates between two ids so a new gesture is registered before the old one is removed.
    private readonly HotKeySlot _voiceHotKey = new(0x574B, 0x574C);
    private readonly HotKeySlot _textHotKey = new(0x574D, 0x574E);
    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    // The window follows the bubble's size; this reference size only fixes the corner it grows from.
    private const double ReferenceSize = 420;
    private const double InitialSize = 92;
    private const double PlacementGap = 8;
    private const double ScreenMargin = 12;

    private readonly Grid _root;
    private readonly IslandPopupWindow _window;
    private readonly DispatcherQueueTimer _shrinkTimer;
    private HorizontalAlignment _horizontalAnchor = HorizontalAlignment.Right;
    private VerticalAlignment _verticalAnchor = VerticalAlignment.Bottom;
    private RectInt32 _referenceBounds;
    private double _scale = 1;
    private Size _targetSize = new(InitialSize, InitialSize);
    private (int Width, int Height) _windowSize;
    private bool _isPlaced;
    private bool _disposed;

    internal VoiceBubbleHost()
    {
        Bubble = new WinoVoiceBubble();
        _root = new Grid();
        _root.Children.Add(Bubble);
        Bubble.TargetSizeChanged += BubbleTargetSizeChanged;

        _shrinkTimer = _root.DispatcherQueue.CreateTimer();
        _shrinkTimer.IsRepeating = false;
        _shrinkTimer.Interval = WinoVoiceBubble.ResizeDuration + TimeSpan.FromMilliseconds(40);
        _shrinkTimer.Tick += ShrinkTimerTick;

        _window = new IslandPopupWindow(_root, "voice bubble")
        {
            MessageFilter = FilterMessage
        };
    }

    internal event EventHandler<VoiceBubbleInputMode>? HotKeyPressed;

    internal WinoVoiceBubble Bubble { get; }

    internal bool IsOpen => _window.IsOpen;


    /// <summary>
    /// Registers <paramref name="gesture"/> as the shortcut that opens the bubble in <paramref name="mode"/>, or removes it
    /// when it is null. A failed registration keeps the previous shortcut, the same rule as the companion shortcut in
    /// <see cref="NativeTrayIcon"/>.
    /// </summary>
    internal bool TrySetHotKey(VoiceBubbleInputMode mode, HotKeyGesture? gesture)
    {
        if (_disposed)
            return false;

        var slot = mode == VoiceBubbleInputMode.Text ? _textHotKey : _voiceHotKey;
        var normalized = gesture?.Normalize();
        if (normalized == slot.Gesture)
            return true;

        if (normalized is null)
        {
            Unregister(slot);
            return true;
        }

        if (!IsRegistrable(normalized.Value, out var key))
            return false;

        var candidateId = slot.ActiveId == slot.PrimaryId ? slot.SecondaryId : slot.PrimaryId;
        if (!RegisterHotKey(_window.Handle, candidateId, ToNativeModifiers(normalized.Value.Modifiers) | ModNoRepeat, (uint)key))
            return false;

        if (slot.ActiveId != 0)
            UnregisterHotKey(_window.Handle, slot.ActiveId);

        slot.ActiveId = candidateId;
        slot.Gesture = normalized;
        return true;
    }

    private sealed class HotKeySlot(int primaryId, int secondaryId)
    {
        public int PrimaryId { get; } = primaryId;
        public int SecondaryId { get; } = secondaryId;
        public int ActiveId { get; set; }
        public HotKeyGesture? Gesture { get; set; }
    }

    internal static bool IsRegistrable(HotKeyGesture gesture, out Windows.System.VirtualKey key)
    {
        key = Windows.System.VirtualKey.None;
        return gesture.IsValid &&
               !gesture.Modifiers.HasFlag(ModifierKeys.Command) &&
               Enum.TryParse(gesture.Key, true, out key) &&
               key is not (Windows.System.VirtualKey.None or Windows.System.VirtualKey.F12);
    }

    private void Unregister(HotKeySlot slot)
    {
        if (slot.ActiveId != 0)
            UnregisterHotKey(_window.Handle, slot.ActiveId);

        slot.ActiveId = 0;
        slot.Gesture = null;
    }

    private static uint ToNativeModifiers(ModifierKeys modifiers)
    {
        var result = 0u;
        if (modifiers.HasFlag(ModifierKeys.Alt)) result |= ModAlt;
        if (modifiers.HasFlag(ModifierKeys.Control)) result |= ModControl;
        if (modifiers.HasFlag(ModifierKeys.Shift)) result |= ModShift;
        if (modifiers.HasFlag(ModifierKeys.Windows)) result |= ModWin;
        return result;
    }

    internal void ApplyTheme(ElementTheme theme)
    {
        if (!_disposed)
            _window.ApplyTheme(theme);
    }

    /// <summary>
    /// Opens the bubble. At <see cref="VoiceBubblePosition.BottomRight"/> it sits next to the tray icon like the
    /// companion flyout; the other positions use the work area of the monitor under the pointer.
    /// </summary>
    internal void Show(RectInt32? anchor, WindowsTaskbarPosition taskbarPosition, VoiceBubblePosition position)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var isTrayPlacement = position == VoiceBubblePosition.BottomRight;
        nint monitorHandle;
        if (!isTrayPlacement && GetCursorPos(out var cursor))
            monitorHandle = MonitorFromPoint(cursor, MonitorDefaultToNearest);
        else if (anchor is { } icon)
            monitorHandle = MonitorFromPoint(new POINT { X = icon.X + (icon.Width / 2), Y = icon.Y + (icon.Height / 2) }, MonitorDefaultToNearest);
        else
            monitorHandle = MonitorFromWindow(FindWindowW("Shell_TrayWnd", null), MonitorDefaultToNearest);

        var monitorInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitorHandle, ref monitorInfo))
            throw CreateWin32Exception("Could not resolve the voice bubble monitor.");

        // The island reports a rasterization scale of 1 until it has been shown, so size from the monitor's DPI.
        _scale = GetDpiForMonitor(monitorHandle, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX > 0
            ? dpiX / 96D * UiScale.UiScaleController.Factor
            : Math.Max(1D, _window.RasterizationScale);

        var work = monitorInfo.rcWork;
        if (isTrayPlacement)
        {
            var reference = (int)Math.Ceiling(ReferenceSize * _scale);
            var gap = Math.Max(1, (int)Math.Round(PlacementGap * _scale));
            var workArea = new CompanionRect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
            var iconRect = anchor is { } anchorRect
                ? new CompanionRect(anchorRect.X, anchorRect.Y, anchorRect.Width, anchorRect.Height)
                : (CompanionRect?)null;

            var bounds = CompanionFlyoutPlacementCalculator.Calculate(workArea, iconRect, taskbarPosition, reference, reference, gap);
            _referenceBounds = new RectInt32(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            _horizontalAnchor = taskbarPosition == WindowsTaskbarPosition.Left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            _verticalAnchor = taskbarPosition switch
            {
                WindowsTaskbarPosition.Top => VerticalAlignment.Top,
                WindowsTaskbarPosition.Left or WindowsTaskbarPosition.Right => VerticalAlignment.Center,
                _ => VerticalAlignment.Bottom
            };
        }
        else
        {
            // The bubble draws its own shadow margin, so a small margin keeps it visually off the screen edge.
            var margin = (int)Math.Round(ScreenMargin * _scale);
            _referenceBounds = new RectInt32(
                work.Left + margin,
                work.Top + margin,
                Math.Max(1, work.Right - work.Left - (2 * margin)),
                Math.Max(1, work.Bottom - work.Top - (2 * margin)));
            _horizontalAnchor = position switch
            {
                VoiceBubblePosition.TopLeft or VoiceBubblePosition.BottomLeft => HorizontalAlignment.Left,
                VoiceBubblePosition.Center => HorizontalAlignment.Center,
                _ => HorizontalAlignment.Right
            };
            _verticalAnchor = position switch
            {
                VoiceBubblePosition.TopLeft or VoiceBubblePosition.TopRight => VerticalAlignment.Top,
                VoiceBubblePosition.Center => VerticalAlignment.Center,
                _ => VerticalAlignment.Bottom
            };
        }

        Bubble.HorizontalAlignment = _horizontalAnchor;
        Bubble.VerticalAlignment = _verticalAnchor;
        _windowSize = default;
        _isPlaced = true;
        _shrinkTimer.Stop();
        ApplySize(_targetSize);
        _window.Show();
    }

    internal void Hide()
    {
        if (!_disposed)
            _window.Hide();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Bubble.TargetSizeChanged -= BubbleTargetSizeChanged;
        _shrinkTimer.Stop();
        _shrinkTimer.Tick -= ShrinkTimerTick;

        try
        {
            Unregister(_voiceHotKey);
            Unregister(_textHotKey);
        }
        finally
        {
            _window.Dispose();
        }
    }

    private void BubbleTargetSizeChanged(object? sender, Size size)
    {
        var growing = size.Width > _targetSize.Width || size.Height > _targetSize.Height;
        var shrinking = size.Width < _targetSize.Width || size.Height < _targetSize.Height;
        var previous = _targetSize;
        _targetSize = size;

        if (!_isPlaced)
            return;

        // Grow before the bubble animates outwards and shrink after it has finished, so it is never clipped.
        if (growing)
            ApplySize(new Size(Math.Max(size.Width, previous.Width), Math.Max(size.Height, previous.Height)));

        if (shrinking)
        {
            _shrinkTimer.Stop();
            _shrinkTimer.Start();
        }
    }

    private void ShrinkTimerTick(DispatcherQueueTimer sender, object args) => ApplySize(_targetSize);

    private void ApplySize(Size size)
    {
        if (_disposed || !_isPlaced)
            return;

        var width = Math.Max(1, (int)Math.Ceiling(size.Width * _scale));
        var height = Math.Max(1, (int)Math.Ceiling(size.Height * _scale));
        if ((width, height) == _windowSize)
            return;

        var reference = _referenceBounds;
        var x = _horizontalAnchor switch
        {
            HorizontalAlignment.Left => reference.X,
            HorizontalAlignment.Center => reference.X + ((reference.Width - width) / 2),
            _ => reference.X + reference.Width - width
        };
        var y = _verticalAnchor switch
        {
            VerticalAlignment.Top => reference.Y,
            VerticalAlignment.Center => reference.Y + ((reference.Height - height) / 2),
            _ => reference.Y + reference.Height - height
        };

        _windowSize = (width, height);
        _window.SetBounds(x, y, width, height);
    }

    private bool FilterMessage(uint message, nuint wParam, nint lParam)
    {
        var hotKeyId = unchecked((int)wParam);
        if (message != WmHotKey || hotKeyId == 0 || (hotKeyId != _voiceHotKey.ActiveId && hotKeyId != _textHotKey.ActiveId))
            return false;

        try
        {
            HotKeyPressed?.Invoke(this, hotKeyId == _textHotKey.ActiveId ? VoiceBubbleInputMode.Text : VoiceBubbleInputMode.Voice);
        }
        catch
        {
        }

        return true;
    }

    private static InvalidOperationException CreateWin32Exception(string message)
        => new($"{message} LastError: {Marshal.GetLastWin32Error()}.");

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
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint windowHandle, int id, uint modifiers, uint virtualKey);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint windowHandle, int id);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(POINT point, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT point);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint windowHandle, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string className, string? windowName);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MONITORINFO monitorInfo);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);
}
