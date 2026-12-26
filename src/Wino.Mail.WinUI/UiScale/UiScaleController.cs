using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Content;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Serilog;
using Windows.Graphics;
using WinUIEx;
using Wino.Mail.WinUI.Models;
using Wino.Core.Domain.Interfaces;


namespace Wino.Mail.WinUI.UiScale;

// Issue #1195 experiment. Microsoft.UI.Xaml.Window does not expose the DesktopChildSiteBridge it hosts its content in,
// and OverrideScale only exists on the bridge. Every bridge, the windows' own and those of our DesktopWindowXamlSource
// islands, is created through the public IDesktopChildSiteBridgeStatics::Create, so the shared vtable slot of that
// factory is redirected once at startup to see each new bridge and its parent window. If WinUI ever stops creating
// bridges this way, nothing is captured, the setting stays disabled and everything renders at the monitor's scale.
internal static unsafe partial class UiScaleController
{
    private const int CreateSlot = 6;
    private const uint PageReadWrite = 0x04;
    private static readonly Guid IidDesktopChildSiteBridgeStatics = new("ab6b82de-6a47-5de3-a860-613c8db679ab");

    private static delegate* unmanaged[Stdcall]<nint, nint, ulong, nint*, int> s_originalCreate;
    private static readonly object s_lock = new();
    private static readonly List<(nint Bridge, ulong Parent)> s_pending = [];
    private static readonly List<BridgeEntry> s_bridges = [];
    private static readonly Dictionary<WindowEx, WindowEntry> s_windows = [];
    private static bool s_installAttempted;
    private static bool s_hooked;
    private static IPreferencesService? s_preferences;

    private sealed class BridgeEntry(DesktopChildSiteBridge bridge, ulong parent, AppWindow? appWindow)
    {
        public DesktopChildSiteBridge Bridge { get; } = bridge;
        public ulong Parent { get; } = parent;
        public AppWindow? AppWindow { get; } = appWindow;
        public float LastParentScale { get; set; }
    }

    private sealed class WindowEntry(WinoWindowKind kind, double baseMinWidth, double baseMinHeight)
    {
        public WinoWindowKind Kind { get; } = kind;
        public double BaseMinWidth { get; } = baseMinWidth;
        public double BaseMinHeight { get; } = baseMinHeight;
        public double AppliedFactor { get; set; } = 1;
    }

    public static bool IsAvailable
    {
        get { lock (s_lock) return s_hooked && s_bridges.Count > 0; }
    }

    public static double Factor => IsAvailable ? Preferences.UiScalePercent / 100d : 1d;

    private static IPreferencesService Preferences
    {
        get
        {
            if (s_preferences is null)
            {
                s_preferences = WinoApplication.Current.Services.GetRequiredService<IPreferencesService>();
                s_preferences.PropertyChanged += PreferencesChanged;
            }

            return s_preferences;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool VirtualProtect(nint address, nuint size, uint protect, out uint old);

    public static void InstallHook()
    {
        if (s_installAttempted) return;
        s_installAttempted = true;

        try
        {
            using var factory = WinRT.ActivationFactory.Get("Microsoft.UI.Content.DesktopChildSiteBridge", IidDesktopChildSiteBridgeStatics);
            var vtable = *(nint**)factory.ThisPtr;
            var slot = (nint)(vtable + CreateSlot);

            if (!VirtualProtect(slot, (nuint)IntPtr.Size, PageReadWrite, out var old))
            {
                Log.Warning("UI scale: could not unprotect the site bridge factory ({Error})", Marshal.GetLastPInvokeError());
                return;
            }

            s_originalCreate = (delegate* unmanaged[Stdcall]<nint, nint, ulong, nint*, int>)vtable[CreateSlot];
            vtable[CreateSlot] = (nint)(delegate* unmanaged[Stdcall]<nint, nint, ulong, nint*, int>)&CreateHook;
            VirtualProtect(slot, (nuint)IntPtr.Size, old, out _);
            s_hooked = true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "UI scale: site bridge hook not installed");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateHook(nint self, nint compositor, ulong parentWindowId, nint* result)
    {
        var hr = s_originalCreate(self, compositor, parentWindowId, result);
        if (hr < 0 || *result == 0)
            return hr;

        try
        {
            Marshal.AddRef(*result);
            lock (s_lock) s_pending.Add((*result, parentWindowId));
            DispatcherQueue.GetForCurrentThread()?.TryEnqueue(DispatcherQueuePriority.High, ProcessPending);
        }
        catch
        {
        }

        return hr;
    }

    private static void ProcessPending()
    {
        (nint Bridge, ulong Parent)[] pending;
        lock (s_lock)
        {
            pending = [.. s_pending];
            s_pending.Clear();
        }

        foreach (var (pointer, parent) in pending)
        {
            try
            {
                var bridge = WinRT.MarshalInspectable<DesktopChildSiteBridge>.FromAbi(pointer);
                AppWindow? appWindow = null;
                try { appWindow = AppWindow.GetFromWindowId(new WindowId(parent)); } catch { }

                var entry = new BridgeEntry(bridge, parent, appWindow);
                if (appWindow is not null)
                    appWindow.Changed += (_, _) => ReapplyIfMonitorChanged(entry);

                lock (s_lock) s_bridges.Add(entry);
                ApplyBridge(entry);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "UI scale: could not take a captured site bridge");
            }
            finally
            {
                Marshal.Release(pointer);
            }
        }
    }

    public static void RegisterWindow(WindowEx window, WinoWindowKind kind)
    {
        var entry = new WindowEntry(kind, window.MinWidth, window.MinHeight);
        lock (s_lock) s_windows[window] = entry;
        window.Closed += (_, _) => UnregisterWindow(window);
        ApplyWindow(window, entry);
    }

    private static void UnregisterWindow(WindowEx window)
    {
        lock (s_lock)
        {
            s_windows.Remove(window);
            s_bridges.RemoveAll(b => b.Bridge.IsClosed || b.Parent == window.AppWindow.Id.Value);
        }
    }

    private static void PreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(IPreferencesService.UiScalePercent)) return;

        BridgeEntry[] bridges;
        KeyValuePair<WindowEx, WindowEntry>[] windows;
        lock (s_lock)
        {
            s_bridges.RemoveAll(b => b.Bridge.IsClosed);
            bridges = [.. s_bridges];
            windows = [.. s_windows];
        }

        foreach (var window in windows)
            window.Key.DispatcherQueue.TryEnqueue(() => ApplyWindow(window.Key, window.Value));

        foreach (var bridge in bridges)
            bridge.Bridge.DispatcherQueue.TryEnqueue(() => ApplyBridge(bridge));
    }

    private static void ReapplyIfMonitorChanged(BridgeEntry entry)
    {
        if (!entry.Bridge.IsClosed && entry.Bridge.SiteView.ParentScale != entry.LastParentScale)
            ApplyBridge(entry);
    }

    private static void ApplyBridge(BridgeEntry entry)
    {
        if (entry.Bridge.IsClosed) return;

        try
        {
            var parentScale = entry.Bridge.SiteView.ParentScale;
            if (parentScale <= 0) parentScale = 1f;
            entry.LastParentScale = parentScale;

            // Setting OverrideScale to 0 fails fast inside WinUI, so 100% is the monitor scale itself; a bridge that was
            // never overridden is left alone.
            var factor = (float)Factor;
            if (factor == 1f && entry.Bridge.OverrideScale == 0f) return;
            entry.Bridge.OverrideScale = parentScale * factor;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "UI scale: could not scale a site bridge");
        }
    }

    // WinUIEx keeps Width, Height, MinWidth and MinHeight in units of the monitor's DPI, not of the scaled content, so
    // the minimum sizes follow the factor and windows with a fixed design size keep their content size.
    private static void ApplyWindow(WindowEx window, WindowEntry entry)
    {
        try
        {
            var factor = Factor;
            window.MinWidth = entry.BaseMinWidth * factor;
            window.MinHeight = entry.BaseMinHeight * factor;

            if (entry.Kind != WinoWindowKind.Shell && entry.AppliedFactor != factor && window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
            {
                var size = window.AppWindow.Size;
                var ratio = factor / entry.AppliedFactor;
                window.AppWindow.Resize(new SizeInt32((int)Math.Round(size.Width * ratio), (int)Math.Round(size.Height * ratio)));
            }

            entry.AppliedFactor = factor;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "UI scale: could not size window {Kind}", entry.Kind);
        }
    }
}
