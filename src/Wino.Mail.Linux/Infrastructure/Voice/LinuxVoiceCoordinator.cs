using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.ViewModels.Lifecycle;
using Wino.Mail.ViewModels.Voice;
using Wino.Platform.Linux.Voice;

namespace Wino.Mail.Linux.Infrastructure.Voice;

/// <summary>
/// Wino Assistant's lifetime on Linux (macOS AppDelegate.Voice): <see cref="VoiceAssistantActivation"/> creates the
/// bubble window, its shortcuts and the shared <see cref="VoiceBubbleController"/> while the entitlement grants access
/// and tears them down when it ends or the app stops. Nothing here opens the microphone; the controller does that only
/// when the user starts a request.
/// </summary>
internal sealed class LinuxVoiceCoordinator(IServiceProvider services, IDispatcher dispatcher, IMessenger messenger, IPreferencesService preferences,
    LinuxGlobalShortcuts shortcuts, LinuxVoiceHotKeyAccess access) : IApplicationLifecycleHook
{
    private VoiceAssistantActivation? _activation;
    private LinuxVoiceBubbleHost? _host;
    private VoiceBubbleController? _controller;

    public LinuxVoiceBubbleHost? Host => _host;

    public VoiceBubbleController? Controller => _controller;

    public Task ServicesReadyAsync() => dispatcher.ExecuteOnUIThread(Start);

    public Task StoppingAsync(bool runtimeStarted) => dispatcher.ExecuteOnUIThread(Stop);

    /// <summary>The in-app accelerators: the shortcut of <paramref name="mode"/> while Wino has the focus.</summary>
    public void PressShortcut(VoiceBubbleInputMode mode) => _host?.PressInApp(mode);

    private void Start()
    {
        if (_activation is not null) return;
        messenger.Register<LinuxVoiceCoordinator, PreferenceChangedMessage>(this, static (coordinator, message) => coordinator.PreferenceChanged(message.PropertyName));
        _activation = new VoiceAssistantActivation(services, action => _ = dispatcher.ExecuteOnUIThread(action), CreateVoice, DisposeVoice);
        _activation.Start();
        UpdateActions();
    }

    private void PreferenceChanged(string propertyName)
    {
        if (propertyName == nameof(IPreferencesService.IsVoiceControlEnabled)) _ = dispatcher.ExecuteOnUIThread(UpdateActions);
    }

    private void Stop()
    {
        messenger.UnregisterAll(this);
        _activation?.Dispose();
        _activation = null;
        DisposeVoice();
    }

    private void CreateVoice()
    {
        if (_host is not null || Gio.Application.GetDefault() is not Gtk.Application application) return;

        try
        {
            var navigation = services.GetRequiredService<GtkNavigationService>();
            _host = new LinuxVoiceBubbleHost(application, () => navigation.MainWindow?.Window, shortcuts, access.RaiseChanged);
            _controller = new VoiceBubbleController(_host, new LinuxVoicePlanHost(services, dispatcher), services);
            access.Attach(_controller);
            Serilog.Log.Information("Wino Assistant started.");
        }
        catch (Exception exception)
        {
            Serilog.Log.Error(exception, "Failed to create the voice bubble. Continuing without it.");
            DisposeVoice();
        }
        UpdateActions();
    }

    private void DisposeVoice()
    {
        var running = _host is not null;
        access.Attach(null);
        try
        {
            _controller?.Dispose();
            _host?.Dispose();
        }
        catch (Exception exception)
        {
            Serilog.Log.Warning(exception, "Voice bubble cleanup failed.");
        }

        _controller = null;
        _host = null;
        UpdateActions();
        if (running) Serilog.Log.Information("Wino Assistant stopped.");
    }

    private void UpdateActions()
    {
        var enabled = _host is not null && preferences.IsVoiceControlEnabled;
        var application = Gio.Application.GetDefault();
        AppActions.SetEnabled(application, AppActions.AssistantVoice, enabled);
        AppActions.SetEnabled(application, AppActions.AssistantText, enabled);
    }
}
