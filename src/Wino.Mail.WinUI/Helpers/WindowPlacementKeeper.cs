using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Serilog;
using Windows.Foundation;
using Windows.Storage;
using WinUIEx;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// Keeps the saved size and position of a window when the displays change while it is closed. WinUIEx stores the
/// placement together with the list of displays and ignores all of it when a display was added, removed or resized
/// since. Before the window opens, the saved record gets the current list of displays, so WinUIEx restores it.
/// The placement itself changes only when it no longer fits on the current displays.
/// </summary>
/// <remarks>
/// The record is WinUIEx's own (WindowManager.SavePersistence, 2.9): the display count, then a name and four doubles
/// per display, then a WINDOWPLACEMENT. A record of any other shape is left alone.
/// </remarks>
internal static class WindowPlacementKeeper
{
    private const string ContainerName = "WinUIEx";
    private const string KeyPrefix = "WindowPersistance_";

    // A window at the edge of a display has a few pixels of invisible resize border outside it.
    private const int EdgeTolerance = 16;

    /// <summary>Runs before the window with this WinUIEx persistence id is activated for the first time.</summary>
    public static void AdaptToCurrentDisplays(string persistenceId)
    {
        try
        {
            if (!ApplicationData.Current.LocalSettings.Containers.TryGetValue(ContainerName, out var container) ||
                !container.Values.TryGetValue(KeyPrefix + persistenceId, out var stored) ||
                stored is not string encoded)
            {
                return;
            }

            var displays = MonitorInfo.GetDisplayMonitors();
            if (displays.Count == 0 || !TryRead(Convert.FromBase64String(encoded), out var savedDisplays, out var placement)) return;
            if (savedDisplays.SequenceEqual(displays.Select(static display => display.RectMonitor))) return;

            var saved = placement.NormalPosition;
            placement.NormalPosition = Fit(saved, displays);
            container.Values[KeyPrefix + persistenceId] = Convert.ToBase64String(Write(displays, placement));

            Log.Information("Displays changed since the window {Id} was closed ({Before} to {After}); its size is kept{Moved}",
                persistenceId, savedDisplays.Count, displays.Count, saved == placement.NormalPosition ? string.Empty : " and it is moved into view");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not adapt the saved placement of window {Id} to the current displays", persistenceId);
        }
    }

    private static bool TryRead(byte[] record, out List<Rect> displays, out WindowPlacement placement)
    {
        displays = [];
        placement = default;

        using var reader = new BinaryReader(new MemoryStream(record));
        var count = reader.ReadInt32();
        if (count is < 1 or > 64) return false;

        for (var index = 0; index < count; index++)
        {
            reader.ReadString();
            double left = reader.ReadDouble(), top = reader.ReadDouble(), right = reader.ReadDouble(), bottom = reader.ReadDouble();
            displays.Add(new Rect(new Point(left, top), new Point(right, bottom)));
        }

        var bytes = reader.ReadBytes(Marshal.SizeOf<WindowPlacement>() + 1);
        if (bytes.Length != Marshal.SizeOf<WindowPlacement>()) return false;

        placement = MemoryMarshal.Read<WindowPlacement>(bytes);
        return placement.Length == bytes.Length &&
               placement.NormalPosition.Right > placement.NormalPosition.Left &&
               placement.NormalPosition.Bottom > placement.NormalPosition.Top;
    }

    private static byte[] Write(IList<MonitorInfo> displays, WindowPlacement placement)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(displays.Count);
        foreach (var display in displays)
        {
            writer.Write(display.Name);
            writer.Write(display.RectMonitor.Left);
            writer.Write(display.RectMonitor.Top);
            writer.Write(display.RectMonitor.Right);
            writer.Write(display.RectMonitor.Bottom);
        }

        writer.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<WindowPlacement>(in placement)));
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>The same rectangle when the current displays show all of it, otherwise moved, and shrunk if needed, into the closest one.</summary>
    private static PixelRect Fit(PixelRect window, IList<MonitorInfo> displays)
    {
        var inner = window.Inset(EdgeTolerance);
        if (displays.Sum(display => inner.OverlapWith(display.RectMonitor)) >= inner.Area) return window;

        var target = displays.OrderByDescending(display => window.OverlapWith(display.RectMonitor)).ThenByDescending(static display => display.IsPrimary).First().RectWork;
        var width = Math.Min(window.Right - window.Left, (int)target.Width);
        var height = Math.Min(window.Bottom - window.Top, (int)target.Height);
        var left = Math.Clamp(window.Left, (int)target.Left, (int)target.Right - width);
        var top = Math.Clamp(window.Top, (int)target.Top, (int)target.Bottom - height);
        return new PixelRect(left, top, left + width, top + height);
    }

    /// <summary>The Win32 RECT.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
    {
        public double Area => (double)(Right - Left) * (Bottom - Top);

        public PixelRect Inset(int amount)
            => Right - Left > 2 * amount && Bottom - Top > 2 * amount
                ? new PixelRect(Left + amount, Top + amount, Right - amount, Bottom - amount)
                : this;

        public double OverlapWith(Rect display)
            => Math.Max(0, Math.Min(Right, display.Right) - Math.Max(Left, display.Left)) *
               Math.Max(0, Math.Min(Bottom, display.Bottom) - Math.Max(Top, display.Top));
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
}
