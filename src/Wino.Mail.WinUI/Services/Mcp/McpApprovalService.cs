#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Serilog;
using Windows.Graphics;
using Windows.Security.Credentials.UI;
using Windows.Storage.Pickers;
using WinRT.Interop;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Services.Assistant;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Mcp;
using Wino.Mail.WinUI.Extensions;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services.Overlay;
using Wino.Mail.WinUI.Services.Voice;
using Wino.Mail.WinUI.ThirdParty.DesktopFlyouts;
using Wino.Mail.WinUI.Views.Mcp;
using Wino.Platform.Windows.Interfaces;

namespace Wino.Mail.WinUI.Services.Mcp;

/// <summary>
/// The small window next to the tray icon that asks the user about requests of AI apps. It opens without taking the
/// focus, works while the Wino window is closed or locked, and closes when no request is left.
/// </summary>
internal sealed partial class McpApprovalService : IMcpApprovalHost, IDisposable
{
    private const uint MonitorDefaultToPrimary = 1;
    private const int MdtEffectiveDpi = 0;
    private const double ViewWidth = 464;
    private const double PlacementGap = 0;
    private const double ChromeHeight = 330;
    private const double MinimumContentHeight = 160;

    private readonly DispatcherQueue _dispatcher;
    private readonly INativeAppService _nativeApp;
    private readonly INewThemeService _theme;
    private readonly IUnderlyingThemeService _underlyingTheme;
    private readonly IMcpApprovalQueue _queue;
    private readonly MailEngineHost _engineHost;
    private readonly McpApprovalViewModel _viewModel;
    private readonly Func<RectInt32?> _getAnchor;
    private McpApprovalView? _view;
    private IslandPopupWindow? _window;
    private double _scale = 1;
    private bool _disposed;

    internal McpApprovalService(IServiceProvider services, DispatcherQueue dispatcher, INativeAppService nativeApp, Func<RectInt32?> getAnchor)
    {
        _dispatcher = dispatcher;
        _nativeApp = nativeApp;
        _getAnchor = getAnchor;
        _theme = services.GetRequiredService<INewThemeService>();
        _underlyingTheme = services.GetRequiredService<IUnderlyingThemeService>();
        _queue = services.GetRequiredService<IMcpApprovalQueue>();
        _engineHost = services.GetRequiredService<MailEngineHost>();
        _viewModel = services.GetRequiredService<McpApprovalViewModel>();
        _viewModel.Host = this;

        // Wino Assistant sets the same host, but it only runs with Wino Intelligence.
        if (WinoApplication.Current is App app)
            services.GetRequiredService<AgentPlanExecutor>().Host ??= new VoicePlanHost(app);

        _theme.ElementThemeChanged += OnThemeChanged;
        _queue.CurrentChanged += OnCurrentChanged;
        var windows = services.GetRequiredService<IWinoWindowManager>();
        _queue.IsAppWindowOpen = () => windows.GetWindow(WinoWindowKind.Shell) is not null;
        _queue.IsAttended = true;
        OnCurrentChanged(this, EventArgs.Empty);
    }

    public async Task<bool> VerifyBiometricAsync()
    {
        if (_window is not { } window)
            return false;

        try
        {
            return await UserConsentVerifierInterop.RequestVerificationForWindowAsync(window.Handle, Translator.AppLock_HelloPrompt) == UserConsentVerificationResult.Verified;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Windows Hello verification failed in the approval window.");
            return false;
        }
    }

    public async Task<string?> PickFileAsync()
    {
        if (_window is not { } window)
            return null;

        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, window.Handle);
        return (await picker.PickSingleFileAsync())?.Path is { Length: > 0 } path && File.Exists(path) ? path : null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _queue.IsAttended = false;
        _queue.CurrentChanged -= OnCurrentChanged;
        _theme.ElementThemeChanged -= OnThemeChanged;
        _view?.Close();
        _window?.Dispose();
        _window = null;
        _view = null;
    }

    private void OnCurrentChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(ShowCurrent);

    private void ShowCurrent()
    {
        if (_disposed)
            return;

        try
        {
            if (_queue.Current is null)
            {
                _viewModel.Refresh();
                _window?.Hide();
                return;
            }

            var view = EnsureWindow();
            ApplyTheme();
            _viewModel.Refresh();
            Place(view.DesiredSize.Height);
            _window!.ShowWithoutActivation();
            view.Announce();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "The approval window could not open.");
            if (_queue.Current is { } request)
                _queue.Answer(request.Id, Wino.Core.Domain.Models.Mcp.McpApprovalAnswer.Declined);
        }
    }

    private McpApprovalView EnsureWindow()
    {
        if (_view is { } existing && _window is not null)
            return existing;

        var view = new McpApprovalView(_viewModel, _engineHost) { Width = ViewWidth };
        view.SizeChanged += (_, args) => Place(args.NewSize.Height);

        // A canvas measures the view without a height limit, so the window can follow the view's own height.
        var root = new Canvas();
        root.Children.Add(view);
        _window = new IslandPopupWindow(root, "approval");
        _view = view;
        return view;
    }

    private void Place(double height)
    {
        if (_window is not { } window || _view is not { } view)
            return;

        var anchor = _getAnchor();
        var point = anchor is { } icon ? new POINT { X = icon.X + (icon.Width / 2), Y = icon.Y + (icon.Height / 2) } : default;
        var monitor = MonitorFromPoint(point, MonitorDefaultToPrimary);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(monitor, ref info))
            return;

        // The island reports a scale of 1 until it has been shown, so the size comes from the monitor.
        _scale = GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpi, out _) == 0 && dpi > 0
            ? dpi / 96D * UiScale.UiScaleController.Factor
            : Math.Max(1D, window.RasterizationScale);

        var work = new CompanionRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right - info.rcWork.Left, info.rcWork.Bottom - info.rcWork.Top);
        view.MaximumContentHeight = Math.Max(MinimumContentHeight, (work.Height / _scale) - ChromeHeight);
        if (height <= 0)
        {
            view.Measure(new Windows.Foundation.Size(ViewWidth, double.PositiveInfinity));
            height = view.DesiredSize.Height;
        }

        var bounds = CompanionFlyoutPlacementCalculator.Calculate(
            work,
            anchor is { } rect ? new CompanionRect(rect.X, rect.Y, rect.Width, rect.Height) : null,
            _nativeApp.GetTaskbarPosition(),
            (int)Math.Ceiling(ViewWidth * _scale),
            Math.Clamp((int)Math.Ceiling(height * _scale), 1, work.Height),
            (int)Math.Round(PlacementGap * _scale));
        window.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private void OnThemeChanged(object? sender, ApplicationElementTheme theme) => _dispatcher.TryEnqueue(ApplyTheme);

    private void ApplyTheme()
    {
        if (_window is not { } window || _view is not { } view)
            return;

        var isDark = _theme.RootTheme == ApplicationElementTheme.Default ? _underlyingTheme.IsUnderlyingThemeDark() : _theme.RootTheme.ToWindowsElementTheme() == ElementTheme.Dark;
        window.ApplyTheme(isDark ? ElementTheme.Dark : ElementTheme.Light);
        view.IsDark = isDark;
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
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(POINT point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MONITORINFO monitorInfo);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint monitor, int dpiType, out uint dpiX, out uint dpiY);
}
