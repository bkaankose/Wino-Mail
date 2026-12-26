using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.ViewManagement;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Rendering;
using Wino.Tuval.Primitives;

namespace Wino.Mail.WinUI.Rendering;

/// <summary>
/// Gives a reader the app's accent colour for the line under found dates and tells it when the accent changes: the
/// user's accent in Personalization, or the Windows accent the app follows. <see cref="Start"/> is paired with
/// <see cref="Stop"/>, because the theme service and the system object keep their subscribers alive.
/// </summary>
internal sealed partial class ReaderAccentWatcher
{
    private readonly EngineReaderPresentation _presentation;
    private readonly DispatcherQueue _dispatcherQueue;
    private INewThemeService? _themeService;
    private UISettings? _uiSettings;

    public ReaderAccentWatcher(EngineReaderPresentation presentation, DispatcherQueue dispatcherQueue)
    {
        _presentation = presentation;
        _dispatcherQueue = dispatcherQueue;
    }

    public void Start()
    {
        Stop();

        _presentation.HighlightLineColorSource = ResolveLineColor;
        _themeService = WinoApplication.Current.Services.GetService<INewThemeService>();
        if (_themeService is not null)
            _themeService.AccentColorChanged += ThemeServiceAccentColorChanged;

        _uiSettings = new UISettings();
        _uiSettings.ColorValuesChanged += UISettingsColorValuesChanged;
    }

    public void Stop()
    {
        if (_themeService is { } themeService)
            themeService.AccentColorChanged -= ThemeServiceAccentColorChanged;
        _themeService = null;

        if (_uiSettings is { } uiSettings)
            uiSettings.ColorValuesChanged -= UISettingsColorValuesChanged;
        _uiSettings = null;
    }

    private void ThemeServiceAccentColorChanged(object? sender, string e) => QueueNotify();

    private void UISettingsColorValuesChanged(UISettings sender, object args) => QueueNotify();

    private void QueueNotify()
        => _dispatcherQueue.TryEnqueue(() =>
        {
            if (_uiSettings is not null)
                _presentation.NotifyAccentChanged();
        });

    // The same shades the app's accent text uses on each background: darker on a light reader, lighter on a dark one.
    private Rgba? ResolveLineColor(bool isDark)
    {
        if (_presentation.IsHighContrast)
            return TryGetResourceColor("SystemColorHighlightColor", out var highlight) ? ToRgba(highlight) : null;

        if (TryGetResourceColor(isDark ? "SystemAccentColorLight2" : "SystemAccentColorDark1", out var accent))
            return ToRgba(accent);

        try
        {
            return ToRgba((_uiSettings ?? new UISettings()).GetColorValue(isDark ? UIColorType.AccentLight2 : UIColorType.AccentDark1));
        }
        catch (Exception ex)
        {
            Serilog.Log.Debug(ex, "The accent colour is unavailable for the reader.");
            return null;
        }
    }

    private static bool TryGetResourceColor(string key, out Color color)
    {
        if (Application.Current?.Resources is { } resources && resources.TryGetValue(key, out var value) && value is Color found)
        {
            color = found;
            return true;
        }

        color = default;
        return false;
    }

    private static Rgba ToRgba(Color color) => new(color.R, color.G, color.B, 255);
}
