#nullable enable
using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// Opens and closes the palette on every head. The head creates it once its <see cref="ICommandPaletteHost"/> exists,
/// calls <see cref="Start"/>, and sends <see cref="CommandPaletteToggleRequested"/> from its in-app shortcut. The
/// palette closes when a command runs, on Esc, when its window loses focus, when the app locks and when it is turned off.
/// </summary>
public sealed class CommandPaletteController : IDisposable
{
    private readonly ICommandPaletteHost _host;
    private readonly ICommandPaletteService _service;
    private readonly IMessenger _messenger;
    private readonly IDispatcher _dispatcher;
    private readonly IAppLockService? _appLock;
    private readonly ILogger _logger = Log.ForContext<CommandPaletteController>();
    private bool _isOpening;
    private bool _started;
    private bool _disposed;

    public CommandPaletteController(ICommandPaletteHost host, IServiceProvider services)
    {
        _host = host;
        _service = services.GetRequiredService<ICommandPaletteService>();
        _messenger = services.GetRequiredService<IMessenger>();
        _dispatcher = services.GetRequiredService<IDispatcher>();
        _appLock = services.GetService<IAppLockService>();
        ViewModel = services.GetRequiredService<CommandPaletteViewModel>();
    }

    /// <summary>The singleton the head's palette view binds to.</summary>
    public CommandPaletteViewModel ViewModel { get; }

    public bool IsOpen { get; private set; }

    /// <summary>UI thread. Connects the host, the view model and the toggle message.</summary>
    public void Start()
    {
        if (_started || _disposed)
            return;

        _started = true;
        _service.Host = _host;
        _host.Deactivated += HostDeactivated;
        ViewModel.CloseRequested += ViewModelCloseRequested;
        if (_appLock is not null)
            _appLock.StateChanged += AppLockStateChanged;

        _messenger.Register<CommandPaletteController, CommandPaletteToggleRequested>(this, static (controller, message) => controller.Post(controller.Toggle));
        _messenger.Register<CommandPaletteController, PreferenceChangedMessage>(this, static (controller, message) =>
        {
            if (message.PropertyName == nameof(IPreferencesService.IsCommandPaletteEnabled))
                controller.Post(controller.CloseIfUnavailable);
        });
    }

    /// <summary>Opens the palette, or closes it when it is open.</summary>
    public Task ToggleAsync()
    {
        if (IsOpen)
        {
            Close();
            return Task.CompletedTask;
        }

        return OpenAsync();
    }

    private void Toggle() => _ = ToggleAsync();

    public async Task OpenAsync()
    {
        if (_disposed || IsOpen || _isOpening || !_service.IsEnabled || !_host.CanOpen)
            return;

        _isOpening = true;
        try
        {
            await ViewModel.OpenAsync();
            if (_disposed || !_service.IsEnabled || !_host.CanOpen)
                return;

            _host.Show();
            IsOpen = true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "The command palette could not open.");
        }
        finally
        {
            _isOpening = false;
        }
    }

    public void Close()
    {
        if (!IsOpen)
            return;

        IsOpen = false;
        _host.Hide();
        ViewModel.Reset();
    }

    private void CloseIfUnavailable()
    {
        if (!_service.IsEnabled || !_host.CanOpen)
            Close();
    }

    private void HostDeactivated(object? sender, EventArgs e) => Post(Close);

    private void ViewModelCloseRequested(object? sender, EventArgs e) => Post(Close);

    private void AppLockStateChanged(object? sender, EventArgs e)
    {
        if (_appLock is { IsLocked: true })
            Post(Close);
    }

    private void Post(Action action) => _ = _dispatcher.ExecuteOnUIThread(action);

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _messenger.UnregisterAll(this);
        _host.Deactivated -= HostDeactivated;
        ViewModel.CloseRequested -= ViewModelCloseRequested;
        if (_appLock is not null)
            _appLock.StateChanged -= AppLockStateChanged;
        if (ReferenceEquals(_service.Host, _host))
            _service.Host = null;
        Close();
    }
}
