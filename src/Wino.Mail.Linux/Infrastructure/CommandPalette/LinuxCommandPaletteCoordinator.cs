using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.ViewModels.CommandPalette;
using Wino.Mail.ViewModels.Lifecycle;

namespace Wino.Mail.Linux.Infrastructure.CommandPalette;

/// <summary>
/// The command palette's lifetime on Linux, for every user: creates <see cref="LinuxCommandPaletteHost"/> and the shared
/// <see cref="CommandPaletteController"/> once the services are ready, keeps the in-app accelerator of
/// <see cref="AppActions.CommandPalette"/> in step with the palette's preferences, and tears both down when the app stops.
/// </summary>
internal sealed class LinuxCommandPaletteCoordinator(IServiceProvider services, IDispatcher dispatcher, IMessenger messenger, ICommandPaletteService palette)
    : IApplicationLifecycleHook
{
    private LinuxCommandPaletteHost? _host;
    private CommandPaletteController? _controller;

    public LinuxCommandPaletteHost? Host => _host;

    public CommandPaletteController? Controller => _controller;

    /// <summary>The accelerator registered for the palette, or null while it is off.</summary>
    public string? Accelerator { get; private set; }

    public Task ServicesReadyAsync() => dispatcher.ExecuteOnUIThread(Start);

    public Task StoppingAsync(bool runtimeStarted) => dispatcher.ExecuteOnUIThread(Stop);

    private void Start()
    {
        if (_host is not null || Gio.Application.GetDefault() is not Adw.Application application) return;
        try
        {
            _host = new LinuxCommandPaletteHost(services);
            _controller = new CommandPaletteController(_host, services);
            _controller.Start();
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to create the command palette. Continuing without it.");
            Dispose();
            return;
        }

        messenger.Register<LinuxCommandPaletteCoordinator, PreferenceChangedMessage>(this, static (coordinator, message) => coordinator.PreferenceChanged(message.PropertyName));
        UpdateAccelerator();
#if DEBUG
        if (application.LookupAction("debug-quit") is not null) Diagnostics.CommandPaletteDebugActions.Register(application, services);
#endif
    }

    private void Stop()
    {
        messenger.UnregisterAll(this);
        Dispose();
        if (Gio.Application.GetDefault() is Gtk.Application application) AppActions.SetCommandPaletteAccelerator(application, null);
        Accelerator = null;
    }

    private void PreferenceChanged(string propertyName)
    {
        if (propertyName is nameof(IPreferencesService.IsCommandPaletteEnabled) or nameof(IPreferencesService.CommandPaletteHotKeyKey)
            or nameof(IPreferencesService.CommandPaletteHotKeyModifiers))
            _ = dispatcher.ExecuteOnUIThread(UpdateAccelerator);
    }

    private void UpdateAccelerator()
    {
        if (Gio.Application.GetDefault() is not Gtk.Application application) return;
        var gesture = palette.Gesture;
        Accelerator = _host is not null && palette.IsEnabled ? ShortcutKeys.Accelerator(gesture.Modifiers, gesture.Key) : null;
        AppActions.SetCommandPaletteAccelerator(application, Accelerator);
        Serilog.Log.Debug("Command palette shortcut: {Accelerator}.", Accelerator ?? "off");
    }

    private void Dispose()
    {
        try
        {
            _controller?.Dispose();
            _host?.Dispose();
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Command palette cleanup failed.");
        }
        _controller = null;
        _host = null;
    }
}
