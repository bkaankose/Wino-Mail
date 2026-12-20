using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Mail.ViewModels.Lifecycle;
using Wino.Presentation.Linux;
using Wino.Services;

namespace Wino.Mail.Linux.Infrastructure;

/// <summary>
/// Settings › Personalization › Interface scale (experiment, issue #1195). GDK has no fractional scale an app can set,
/// so the scale is GNOME's text scale: <c>gtk-xft-dpi</c> on the process's <see cref="Gtk.Settings"/>, which every
/// window, popover, menu and dialog and the native mail renderer (<c>GtkSystemSettings.TextScale</c>) follow, plus the
/// WinoIcons glyph sizes, which are pixels. Padding, avatars and other pixel lengths keep their size.
/// </summary>
internal sealed class LinuxUiScaleController(IDispatcher dispatcher, IMessenger messenger, IPreferencesService preferences) : IApplicationLifecycleHook
{
    private const string DpiSetting = "gtk-xft-dpi";
    private const int UnscaledDpi = 96 * 1024;
    private const int DefaultPercent = 100;

    private static int _percent = DefaultPercent;
    private static bool _owned;
    private static bool _watching;

    public static int AppliedPercent => _percent;

    /// <summary>Raised on the main thread after the scale changed; app-lifetime subscribers only.</summary>
    public static event Action? Changed;

    public Task ServicesReadyAsync() => dispatcher.ExecuteOnUIThread(() =>
    {
        messenger.Register<LinuxUiScaleController, PreferenceChangedMessage>(this, static (controller, message) => controller.PreferenceChanged(message.PropertyName));
        Apply(preferences.UiScalePercent);
    });

    public Task StoppingAsync(bool runtimeStarted)
    {
        messenger.UnregisterAll(this);
        return Task.CompletedTask;
    }

    /// <summary>The stored scale from <c>preferences.json</c> before the services exist, so the first window opens at it.</summary>
    public static int LoadPercent(string applicationDataRoot)
    {
        // Never create the data folder here (see WindowStateStore.LoadPlacement).
        if (!File.Exists(Path.Combine(applicationDataRoot, "preferences.json"))) return DefaultPercent;
        try
        {
            return new JsonFileConfigurationService(applicationDataRoot).Get(nameof(IPreferencesService.UiScalePercent), DefaultPercent);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Serilog.Log.Warning(exception, "The interface scale could not be read.");
            return DefaultPercent;
        }
    }

    /// <summary>Applies <paramref name="percent"/> on top of the desktop's text scale. Main thread only.</summary>
    public static void Apply(int percent)
    {
        percent = Math.Clamp(percent, 80, 150);
        var changed = percent != _percent;
        _percent = percent;
        Watch();
        Update();
        if (changed) Changed?.Invoke();
    }

    /// <summary>The desktop's own <c>gtk-xft-dpi</c> (Large Text, the text scaling factor), never the value set here.</summary>
    public static int DesktopDpi()
    {
        if (Gdk.Display.GetDefault() is not { } display) return UnscaledDpi;
        var value = new GObject.Value(0);
        try
        {
            return display.GetSetting(DpiSetting, value) && value.GetInt() is > 0 and var dpi ? dpi : UnscaledDpi;
        }
        finally
        {
            value.Dispose();
        }
    }

    private void PreferenceChanged(string propertyName)
    {
        if (propertyName == nameof(IPreferencesService.UiScalePercent)) _ = dispatcher.ExecuteOnUIThread(() => Apply(preferences.UiScalePercent));
    }

    private static void Update()
    {
        if (Gtk.Settings.GetDefault() is not { } settings) return;
        WinoIcons.Scale = _percent / 100.0;
        if (_percent == DefaultPercent)
        {
            // Hands the setting back to the desktop, so its later changes apply directly again.
            if (_owned) settings.ResetProperty(DpiSetting);
            _owned = false;
            return;
        }

        // A value set by the app wins over the desktop's from then on, so desktop changes arrive through Watch.
        var desktop = DesktopDpi();
        var dpi = (int)Math.Round(desktop * (_percent / 100.0));
        _owned = true;
        if (settings.GtkXftDpi == dpi) return;
        settings.GtkXftDpi = dpi;
        Serilog.Log.Information("Interface scale {Percent}%: gtk-xft-dpi {Dpi} (desktop {Desktop}).", _percent, dpi, desktop);
    }

    private static void Watch()
    {
        if (_watching || Gdk.Display.GetDefault() is not { } display) return;
        _watching = true;
        // The display lives as long as the app, so a raw handler is fine.
        display.OnSettingChanged += static (_, args) =>
        {
            if (args.Setting == DpiSetting && _owned) Update();
        };
    }
}
