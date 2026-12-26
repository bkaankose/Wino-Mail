using System;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services.Overlay;
using Wino.Mail.WinUI.Views.CommandPalette;

namespace Wino.Mail.WinUI.Services.CommandPalette;

/// <summary>
/// The Windows palette window: an <see cref="IslandPopupWindow"/> centred near the top of the Wino window that had
/// the focus, sized to the palette, closed when it loses the foreground. <see cref="CommandPaletteController"/> drives it.
/// </summary>
internal sealed partial class CommandPaletteHost : ICommandPaletteHost
{
    private const double PaletteWidth = 620;
    private const double TopOffset = 120;
    private const double SideMargin = 16;
    private const double BottomMargin = 24;
    private const double PaletteChromeHeight = 112;
    private const double MinimumListHeight = 160;
    private const double MaximumListHeight = 360;
    private const uint MonitorDefaultToNearest = 2;
    private const uint GaRoot = 2;

    private readonly IServiceProvider _services;
    private readonly INewThemeService _themeService;
    private readonly IUnderlyingThemeService _underlyingThemeService;
    private readonly IAppLockService _appLock;
    private readonly IWinoWindowManager _windowManager;
    private readonly ICommandPaletteService _paletteService;
    private CommandPaletteController? _controller;
    private CommandPaletteView? _view;
    private IslandPopupWindow? _window;
    private nint _anchorWindow;
    private double _scale = 1;
    private int _left;
    private int _top;
    private int _width;

    public CommandPaletteHost(
        IServiceProvider services,
        INewThemeService themeService,
        IUnderlyingThemeService underlyingThemeService,
        IAppLockService appLock,
        IWinoWindowManager windowManager,
        ICommandPaletteService paletteService)
    {
        _services = services;
        _themeService = themeService;
        _underlyingThemeService = underlyingThemeService;
        _appLock = appLock;
        _windowManager = windowManager;
        _paletteService = paletteService;
    }

    public event EventHandler Deactivated = delegate { };

    public bool CanOpen
        => !_appLock.IsLocked && _windowManager.GetWindows(WinoWindowKind.Shell).OfType<IWinoShellWindow>().Any(window => !window.IsAppLocked);

    /// <summary>
    /// Starts the palette for this process. Call on the UI thread; repeated calls do nothing. The window itself is
    /// created when the palette first opens.
    /// </summary>
    internal void EnsureStarted()
    {
        if (_controller is not null)
            return;

        _controller = new CommandPaletteController(this, _services);
        _controller.Start();
        _themeService.ElementThemeChanged += ThemeServiceElementThemeChanged;
    }

    public string? FindPlatformConflict(HotKeyGesture gesture)
    {
        var normalized = gesture.Normalize();
        if (normalized.Modifiers != ModifierKeys.Control)
            return null;

        // Fixed accelerators declared in XAML: find in the reader and print in Calendar and event details.
        return normalized.Key.ToUpperInvariant() switch
        {
            "F" => Translator.MailOperation_Find,
            "P" => Translator.MailOperation_Print,
            _ => null
        };
    }

    public void Show()
    {
        if (_controller is null)
            return;

        try
        {
            EnsureWindow(_controller.ViewModel);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not create the command palette window.");
            return;
        }

        if (_window is null || _view is null)
            return;

        _anchorWindow = ResolveAnchorWindow();
        if (_anchorWindow == nint.Zero || !GetWindowRect(_anchorWindow, out var anchor))
            return;

        var dpi = GetDpiForWindow(_anchorWindow);
        _scale = dpi > 0 ? dpi / 96D * UiScale.UiScaleController.Factor : Math.Max(1D, _window.RasterizationScale);

        var anchorWidth = (anchor.Right - anchor.Left) / _scale;
        var anchorHeight = (anchor.Bottom - anchor.Top) / _scale;
        var width = Math.Max(320, Math.Min(PaletteWidth, anchorWidth - (2 * SideMargin)));
        var maximumListHeight = Math.Clamp(anchorHeight - TopOffset - BottomMargin - PaletteChromeHeight, MinimumListHeight, MaximumListHeight);

        _view.Width = width;
        _view.SetMaximumListHeight(maximumListHeight);
        _view.Measure(new Size(width, double.PositiveInfinity));

        var height = _view.DesiredSize.Height > 0 ? _view.DesiredSize.Height : maximumListHeight + PaletteChromeHeight;
        _width = (int)Math.Ceiling(width * _scale);
        _left = anchor.Left + ((anchor.Right - anchor.Left - _width) / 2);
        _top = anchor.Top + (int)Math.Round(TopOffset * _scale);
        ClampToWorkArea(_anchorWindow, ref _left, ref _top, _width);

        ApplyTheme(_themeService.RootTheme);
        _window.SetBounds(_left, _top, _width, (int)Math.Ceiling(height * _scale));
        _window.Show();
        _view.FocusSearch();
    }

    public void Hide() => _window?.Hide(_anchorWindow);

    private void EnsureWindow(CommandPaletteViewModel viewModel)
    {
        if (_window is not null)
            return;

        _view = new CommandPaletteView(viewModel, _paletteService);
        _view.SizeChanged += ViewSizeChanged;
        _view.CloseRequested += ViewCloseRequested;

        // A canvas measures the palette without a height limit, so the window can follow the palette's own height.
        var root = new Canvas();
        root.Children.Add(_view);

        _window = new IslandPopupWindow(root, "command palette");
        _window.Deactivated += WindowDeactivated;
    }

    private nint ResolveAnchorWindow()
    {
        var foreground = IslandPopupWindow.GetForegroundWindowHandle();
        if (IslandPopupWindow.IsOwnProcessWindow(foreground) && foreground != _window?.Handle && GetAncestor(foreground, GaRoot) == foreground)
            return foreground;

        var window = _windowManager.ActiveWindow
                     ?? _windowManager.GetWindow(WinoWindowKind.Shell)
                     ?? _windowManager.GetWindows(WinoWindowKind.Shell).FirstOrDefault();
        return window is null ? nint.Zero : WinRT.Interop.WindowNative.GetWindowHandle(window);
    }

    private void ViewSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_window is not { IsOpen: true } window)
            return;

        var height = Math.Max(1, (int)Math.Ceiling(e.NewSize.Height * _scale));
        window.SetBounds(_left, _top, _width, height);
    }

    private void ViewCloseRequested(object? sender, EventArgs e) => _controller?.Close();

    private void WindowDeactivated(object? sender, EventArgs e) => Deactivated(this, EventArgs.Empty);

    private void ThemeServiceElementThemeChanged(object? sender, ApplicationElementTheme theme)
        => _view?.DispatcherQueue.TryEnqueue(() => ApplyTheme(theme));

    private void ApplyTheme(ApplicationElementTheme theme)
        => _window?.ApplyTheme(theme == ApplicationElementTheme.Default
            ? _underlyingThemeService.IsUnderlyingThemeDark() ? ElementTheme.Dark : ElementTheme.Light
            : theme.ToWindowsElementTheme());

    private static void ClampToWorkArea(nint anchorWindow, ref int left, ref int top, int width)
    {
        var monitorInfo = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(MonitorFromWindow(anchorWindow, MonitorDefaultToNearest), ref monitorInfo))
            return;

        var work = monitorInfo.rcWork;
        left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - 1));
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

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint windowHandle, out RECT rect);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint windowHandle);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint windowHandle, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint windowHandle, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MONITORINFO monitorInfo);
}
