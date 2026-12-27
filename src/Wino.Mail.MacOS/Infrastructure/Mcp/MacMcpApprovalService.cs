using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;
using Wino.Mail.MacOS.Views.Mcp;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Mcp;

namespace Wino.Mail.MacOS.Infrastructure.Mcp;

/// <summary>
/// The window that asks the user about requests of AI apps (Windows McpApprovalService). It opens under the menu bar
/// icon without taking the focus, works while Wino has no window, and closes when no request is left.
/// </summary>
internal sealed class MacMcpApprovalService : IMcpApprovalHost, IDisposable
{
    private const double ScreenMargin = 12;
    private const double MenuBarGap = 6;

    private readonly IMcpApprovalQueue _queue;
    private readonly IAppLockPlatform _appLock;
    private readonly IScreenReaderAnnouncer _announcer;
    private readonly MailEngineHost _engineHost;
    private readonly McpApprovalViewModel _viewModel;
    private readonly Func<CGRect?> _menuBarIconFrame;
    private McpApprovalPanel? _panel;
    private McpApprovalView? _view;
    private Guid _placedRequest;
    private bool _disposed;

    internal MacMcpApprovalService(IServiceProvider services, Func<CGRect?> menuBarIconFrame, Func<bool> isAppWindowOpen)
    {
        _menuBarIconFrame = menuBarIconFrame;
        _queue = services.GetRequiredService<IMcpApprovalQueue>();
        _appLock = services.GetRequiredService<IAppLockPlatform>();
        _announcer = services.GetRequiredService<IScreenReaderAnnouncer>();
        _engineHost = services.GetRequiredService<MailEngineHost>();
        _viewModel = services.GetRequiredService<McpApprovalViewModel>();
        _viewModel.Host = this;

        _queue.CurrentChanged += OnCurrentChanged;
        _queue.IsAppWindowOpen = () =>
        {
            if (NSThread.IsMain) return isAppWindowOpen();
            var isOpen = false;
            NSApplication.SharedApplication.InvokeOnMainThread(() => isOpen = isAppWindowOpen());
            return isOpen;
        };
        _queue.IsAttended = true;
        OnCurrentChanged(this, EventArgs.Empty);
    }

    public Task<bool> VerifyBiometricAsync() => _appLock.VerifyBiometricAsync();

    public Task<string?> PickFileAsync()
    {
        if (_panel is not { } window) return Task.FromResult<string?>(null);
#if DEBUG
        if (Interlocked.Exchange(ref _debugPick, null) is { } picked) return Task.FromResult<string?>(picked);
#endif

        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var picker = NSOpenPanel.OpenPanel;
        picker.CanChooseFiles = true;
        picker.CanChooseDirectories = false;
        picker.AllowsMultipleSelection = false;
        picker.BeginSheet(window, response =>
        {
            completion.TrySetResult((long)response == 1 ? picker.Url?.Path : null);
            picker.Dispose();
        });
        return completion.Task;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.IsAttended = false;
        _queue.CurrentChanged -= OnCurrentChanged;
        _view?.Close();
        _panel?.OrderOut(null);
        _panel?.Close();
        _view = null;
        _panel = null;
    }

    private void OnCurrentChanged(object? sender, EventArgs e) => NSApplication.SharedApplication.BeginInvokeOnMainThread(ShowCurrent);

    private void ShowCurrent()
    {
        if (_disposed) return;
        try
        {
            if (_queue.Current is not { } request)
            {
                if (_panel?.AttachedSheet is { } sheet) _panel.EndSheet(sheet);
                _viewModel.Refresh();
                _panel?.OrderOut(null);
                return;
            }

            var panel = EnsurePanel();
            _viewModel.Refresh();
            Place();
            if (_placedRequest == request.Id && panel.IsVisible) return;
            _placedRequest = request.Id;
            panel.OrderFrontRegardless();
            _announcer.Announce(_viewModel.Title);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "The approval window could not open.");
            if (_queue.Current is { } request) _queue.Answer(request.Id, McpApprovalAnswer.Declined);
        }
    }

    private McpApprovalPanel EnsurePanel()
    {
        if (_panel is { } existing) return existing;
        _view = new McpApprovalView(_viewModel, _engineHost);
        _view.HeightChanged += (_, _) => Place();
        _panel = new McpApprovalPanel(_view, () => _viewModel.DeclineCommand.Execute(null)) { InitialFirstResponder = _view.InitialFocus };
        return _panel;
    }

    /// <summary>
    /// Under the menu bar icon, or in the top right corner without one. A visible window keeps its top edge and its
    /// place, also after the user moved it.
    /// </summary>
    private void Place()
    {
        if (_panel is not { } panel || _view is not { } view || !_viewModel.HasRequest) return;

        var icon = _menuBarIconFrame();
        var screen = (panel.IsVisible ? panel.Screen : null) ?? ScreenFor(icon) ?? NSScreen.MainScreen;
        var area = (screen?.VisibleFrame ?? new CGRect(0, 0, 1440, 900)).Inset((nfloat)ScreenMargin, (nfloat)MenuBarGap);
        var scale = panel.ContentView is UiScaleHostView host ? (double)host.Factor : 1;
        var width = McpApprovalView.ContentWidth * scale;
        var height = Math.Min(view.Fit(area.Height / scale) * scale, area.Height);

        double x;
        double top;
        if (panel.IsVisible)
        {
            x = panel.Frame.X;
            top = panel.Frame.GetMaxY();
        }
        else
        {
            x = icon is { } anchor ? anchor.GetMidX() - (width / 2) : area.GetMaxX() - width;
            top = area.GetMaxY();
        }

        x = Math.Clamp(x, area.X, Math.Max(area.X, area.GetMaxX() - width));
        var y = Math.Clamp(top - height, area.Y, Math.Max(area.Y, area.GetMaxY() - height));
        panel.SetFrame(new CGRect(Math.Round(x), Math.Round(y), width, height), true);
    }

    private static NSScreen? ScreenFor(CGRect? icon)
        => icon is { } rect ? NSScreen.Screens.FirstOrDefault(screen => screen.Frame.Contains(new CGPoint(rect.GetMidX(), rect.GetMidY()))) : null;

#if DEBUG
    private string? _debugPick;

    internal async Task<string> DebugAsync(string[] args)
    {
        var folder = Path.Combine(Path.GetTempPath(), "wino-debug");
        switch (args.FirstOrDefault())
        {
            case "accept" or "decline" or "edit" or "separate" or "attach":
                _view?.DebugPress(args[0]);
                break;
            case "close":
                _panel?.PerformClose(null);
                break;
            case "pin":
                // The bridge logs its command line, so the digits come from a file.
                _view?.DebugType((await File.ReadAllTextAsync(Path.Combine(folder, "mcp-pin"))).Trim());
                break;
            case "attach-file" when args.Length > 1:
                // As if the user picked this file of the bridge folder in the open panel, which needs real input.
                _debugPick = Path.Combine(folder, args[1]);
                _view?.DebugPress("attach");
                break;
            case "cancel-sheet":
                if (_panel?.AttachedSheet is NSOpenPanel sheet) sheet.Cancel(sheet);
                break;
            case "snap" when _panel?.ContentView?.Superview is { } frame:
                frame.LayoutSubtreeIfNeeded();
                using (var picture = frame.BitmapImageRepForCachingDisplayInRect(frame.Bounds))
                {
                    if (picture is null) return "no picture";
                    frame.CacheDisplay(frame.Bounds, picture);
                    using var png = picture.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary());
                    png?.Save(NSUrl.FromFilename(Path.Combine(folder, args[1] + ".png")), true);
                }
                break;
        }

        await Task.Delay(300);
        return $"visible={_panel?.IsVisible == true} key={_panel?.IsKeyWindow == true} appActive={NSApplication.SharedApplication.Active} "
            + $"frame={_panel?.Frame} sheet={_panel?.AttachedSheet?.GetType().Name} {_view?.DebugDescribe()}";
    }
#endif
}
