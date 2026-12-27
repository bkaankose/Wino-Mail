using Wino.Core.Domain.Interfaces;
using Wino.Mail.Linux.Infrastructure;
using Wino.Presentation;
using Wino.Presentation.Linux;
using Wino.Tuval.Gtk;
using Wino.Tuval.Primitives;

namespace Wino.Mail.Linux.Rendering;

/// <summary>
/// The engine's GTK settings with what libadwaita and the theme add: high contrast from the style manager and the
/// selection colours from the app's accent (the system accent when the theme has none). Lives as long as the app.
/// </summary>
internal sealed class LinuxEngineSystemSettings
{
    private readonly INewThemeService _themes;
    private GtkSystemSettings? _settings;

    public LinuxEngineSystemSettings(INewThemeService themes)
    {
        _themes = themes;
    }

    /// <summary>Made on first use, on the GTK main thread; the engine's backend takes it when it is created.</summary>
    public GtkSystemSettings Settings
    {
        get
        {
            if (_settings is { } existing) return existing;
            var settings = _settings = new GtkSystemSettings();
            var styleManager = Adw.StyleManager.GetDefault();
            // App-lifetime handlers on app-lifetime objects: raw handlers are fine here.
            GtkSignals.OnNotify(styleManager, "high-contrast", Update);
            GtkSignals.OnNotify(styleManager, "accent-color", Update);
            _themes.AccentColorChanged += (_, _) => MainLoop.Post(Update);
            LinuxUiScaleController.Changed += Update;
            Update();
            return settings;
        }
    }

    public bool IsHighContrast => Adw.StyleManager.GetDefault().GetHighContrast();

    /// <summary>The app's accent, or the system's when the theme has none, as #RRGGBB.</summary>
    public string? AccentHex => Accent is { } accent ? $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}" : null;

    private WinoRgba? Accent => WinoRgba.FromHexString(_themes.AccentColor) ?? WinoRgba.FromHexString(_themes.GetSystemAccentColorHex());

    /// <summary>The interface scale for mail content (the reader's text zoom); the desktop's own text scale does not reach mail bodies.</summary>
    public static float TextScale => LinuxUiScaleController.AppliedPercent / 100f;

    /// <summary>Raised on the GTK main thread when high contrast, the accent or the interface scale changed.</summary>
    public event EventHandler? Changed;

    private void Update()
    {
        if (_settings is not { } settings) return;
        settings.HighContrast = IsHighContrast;
        if (Accent is { } color)
        {
            settings.SelectionColor = new Rgba(color.R, color.G, color.B, 255);
            settings.SelectionTextColor = Rgba.White;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
