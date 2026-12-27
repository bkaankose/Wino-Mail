using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Mcp;
using Wino.Core.Services.Assistant;
using Wino.Mail.Linux.Infrastructure.Voice;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Mcp;
using Wino.Mail.Rendering;
using Wino.Mail.ViewModels.Lifecycle;
using Wino.Mail.ViewModels.Mcp;
using Wino.Platform.Linux.Services;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Infrastructure.Mcp;

/// <summary>
/// Shows the requests of AI apps in the <see cref="McpApprovalWindow"/> for as long as the app runs (Windows
/// McpApprovalService), also while the main window is hidden or locked. The compositor may leave the window behind
/// others; then a desktop notification brings it forward.
/// </summary>
internal sealed class LinuxMcpApprovalCoordinator(IServiceProvider services, IDispatcher dispatcher, IMcpApprovalQueue queue, LinuxWindowPresence presence)
    : IApplicationLifecycleHook, IMcpApprovalHost
{
    /// <summary>The application action of the notification. The app lock leaves it enabled.</summary>
    public const string ShowActionName = "mcp-approval";

    private const string NotificationId = "mcp-approval";
    private const uint ActivationCheckMilliseconds = 800;

    private McpApprovalViewModel? _viewModel;
    private McpApprovalWindow? _window;
    private Gio.SimpleAction? _action;
    private IDisposable? _activationCheck;
    private bool _notified;

    internal McpApprovalViewModel? ViewModel => _viewModel;

    internal McpApprovalWindow? Window => _window;

    internal bool IsNotified => _notified;

    public Task ServicesReadyAsync() => dispatcher.ExecuteOnUIThread(() =>
    {
        _viewModel = services.GetRequiredService<McpApprovalViewModel>();
        _viewModel.Host = this;
        // Wino Assistant sets a host of the same kind, but it runs only with Wino Intelligence.
        services.GetRequiredService<AgentPlanExecutor>().Host ??= new LinuxVoicePlanHost(services, dispatcher);

        var action = _action = Gio.SimpleAction.New(ShowActionName, null);
        action.OnActivate += (_, _) =>
        {
            if (_window is { IsShown: true } window) window.Window.Present();
        };
        Gio.Application.GetDefault()?.AddAction(action);

        queue.CurrentChanged += OnCurrentChanged;
        queue.IsAppWindowOpen = () => presence.HasWindow;
        queue.IsAttended = true;
        ShowCurrent();
    });

    public Task StoppingAsync(bool runtimeStarted) => dispatcher.ExecuteOnUIThread(() =>
    {
        queue.IsAttended = false;
        queue.CurrentChanged -= OnCurrentChanged;
        if (_action is not null) Gio.Application.GetDefault()?.RemoveAction(ShowActionName);
        _action = null;
        StopAsking();
        _window?.Dispose();
        _window = null;
    });

    /// <summary>Linux has no system check for the app lock, so the PIN is the only way.</summary>
    public Task<bool> VerifyBiometricAsync() => Task.FromResult(false);

    public async Task<string?> PickFileAsync()
        => _window is { } window && await FilePickers.OpenAsync(window.Window, multiple: false, []) is [var path] ? path : null;

    private void OnCurrentChanged(object? sender, EventArgs args) => _ = dispatcher.ExecuteOnUIThread(ShowCurrent);

    private void ShowCurrent()
    {
        if (_viewModel is not { } viewModel || !queue.IsAttended) return;
        try
        {
            StopAsking();
            viewModel.Refresh();
            if (!viewModel.HasRequest)
            {
                _window?.Hide();
                return;
            }

            var window = _window ??= CreateWindow(viewModel);
            window.Show();
            _activationCheck = MainLoop.Delay(ActivationCheckMilliseconds, NotifyWhenBehind);
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "The approval window could not open.");
            if (queue.Current is { } request) queue.Answer(request.Id, McpApprovalAnswer.Declined);
        }
    }

    private McpApprovalWindow CreateWindow(McpApprovalViewModel viewModel)
    {
        var window = new McpApprovalWindow(viewModel, dispatcher, services.GetRequiredService<MailEngineHost>(),
            services.GetRequiredService<IPreferencesService>(), services.GetRequiredService<LinuxEngineSystemSettings>());
        window.ActiveChanged += () =>
        {
            if (window.Window.IsActive) StopAsking();
        };
        return window;
    }

    private void NotifyWhenBehind()
    {
        if (_window is not { IsShown: true } window || window.Window.IsActive || _viewModel is not { HasRequest: true } viewModel) return;
        if (Gio.Application.GetDefault() is not { } application) return;
        var notification = Gio.Notification.New(viewModel.Title);
        notification.SetIcon(Gio.ThemedIcon.New(Program.ApplicationId));
        notification.SetPriority(Gio.NotificationPriority.High);
        notification.SetDefaultAction("app." + ShowActionName);
        application.SendNotification(NotificationId, notification);
        _notified = true;
        Serilog.Log.Information("The approval window is not in front; a notification was sent.");
    }

    private void StopAsking()
    {
        _activationCheck?.Dispose();
        _activationCheck = null;
        if (!_notified) return;
        _notified = false;
        Gio.Application.GetDefault()?.WithdrawNotification(NotificationId);
    }
}
