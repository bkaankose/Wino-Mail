using System;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.WinUI.Services.WidgetsAndTiles;

namespace Wino.Mail.WinUI.Services;

/// <summary>
/// Windows-only shell preferences. They stay out of <see cref="IPreferencesService"/>, so the shared layer, other
/// platforms and Wino Account settings sync never see them. The key matches the former shared preference, so the
/// stored value carries over.
/// </summary>
public sealed class WindowsShellPreferences(IConfigurationService configurationService)
{
    private const string AppModeTaskbarIconSwitchDisabledKey = "IsAppModeTaskbarIconSwitchDisabled";

    /// <summary>Raised when a Live Tiles or widget preference changes, so their content is published again.</summary>
    public event EventHandler? WidgetsAndTilesPreferencesChanged;

    /// <summary>The taskbar icon stays the same when the app mode changes in-app.</summary>
    public bool IsAppModeTaskbarIconSwitchDisabled
    {
        get => configurationService.Get(AppModeTaskbarIconSwitchDisabledKey, false);
        set => configurationService.Set(AppModeTaskbarIconSwitchDisabledKey, value);
    }

    /// <summary>
    /// Mail, Calendar, Contacts and To Do each open in a window of their own. Off, a mode opens in the current window
    /// unless the user asks for a new one. Windows that are open when it changes stay open.
    /// </summary>
    public bool IsSeparateModeWindowsEnabled
    {
        get => configurationService.Get(nameof(IsSeparateModeWindowsEnabled), false);
        set => configurationService.Set(nameof(IsSeparateModeWindowsEnabled), value);
    }

    /// <summary>Raised after <see cref="IsSoftwareRenderingEnabled"/> changed.</summary>
    public event EventHandler? SoftwareRenderingChanged;

    /// <summary>Mail is drawn without the graphics card. It belongs to this device, so it is never synced.</summary>
    public bool IsSoftwareRenderingEnabled
    {
        get => configurationService.Get(nameof(IsSoftwareRenderingEnabled), false);
        set
        {
            if (IsSoftwareRenderingEnabled == value)
                return;

            configurationService.Set(nameof(IsSoftwareRenderingEnabled), value);
            SoftwareRenderingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>When off, widgets show an Enable widgets button and nothing updates them.</summary>
    public bool IsWinoWidgetsEnabled
    {
        get => configurationService.Get(nameof(IsWinoWidgetsEnabled), true);
        set => SetWidgetsAndTilesPreference(nameof(IsWinoWidgetsEnabled), value);
    }

    /// <summary>On by default only where the built-in Start menu shows tiles; elsewhere the user opts in.</summary>
    public bool IsLiveTilesEnabled
    {
        get => configurationService.Get(nameof(IsLiveTilesEnabled), LiveTilesEnabledByDefault);
        set => SetWidgetsAndTilesPreference(nameof(IsLiveTilesEnabled), value, LiveTilesEnabledByDefault);
    }

    private static bool LiveTilesEnabledByDefault => WidgetsAndTilesService.HasLiveTileStartMenu;

    public bool ShowMailOnLiveTiles
    {
        get => configurationService.Get(nameof(ShowMailOnLiveTiles), true);
        set => SetWidgetsAndTilesPreference(nameof(ShowMailOnLiveTiles), value);
    }

    public bool ShowCalendarOnLiveTiles
    {
        get => configurationService.Get(nameof(ShowCalendarOnLiveTiles), true);
        set => SetWidgetsAndTilesPreference(nameof(ShowCalendarOnLiveTiles), value);
    }

    public bool ShowTasksOnLiveTiles
    {
        get => configurationService.Get(nameof(ShowTasksOnLiveTiles), true);
        set => SetWidgetsAndTilesPreference(nameof(ShowTasksOnLiveTiles), value);
    }

    /// <summary>When off, widgets and Live Tiles show only counts and times.</summary>
    public bool ShowDetailsInWidgetsAndTiles
    {
        get => configurationService.Get(nameof(ShowDetailsInWidgetsAndTiles), true);
        set => SetWidgetsAndTilesPreference(nameof(ShowDetailsInWidgetsAndTiles), value);
    }

    private void SetWidgetsAndTilesPreference(string key, bool value, bool defaultValue = true)
    {
        if (configurationService.Get(key, defaultValue) == value)
            return;

        configurationService.Set(key, value);
        WidgetsAndTilesPreferencesChanged?.Invoke(this, EventArgs.Empty);
    }
}
