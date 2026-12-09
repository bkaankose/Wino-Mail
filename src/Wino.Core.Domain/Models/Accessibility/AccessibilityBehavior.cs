using System;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Core.Domain.Models.Accessibility;

/// <summary>
/// The effective Accessibility mode options: an option is in effect only while the platform offers the mode, the mode is
/// on and the option itself is on. Apart from the Accessibility settings page, nothing reads the master preference; every
/// accessibility code path asks this class and returns at once when its flag is false, so the mode turned off, or turned on
/// with every option off, behaves exactly like Wino without it.
/// </summary>
public sealed class AccessibilityBehavior
{
    private readonly IPreferencesService _preferences;
    private readonly IPlatformCapabilities _capabilities;

    public AccessibilityBehavior(IPreferencesService preferences, IPlatformCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        ArgumentNullException.ThrowIfNull(capabilities);

        _preferences = preferences;
        _capabilities = capabilities;
    }

    private bool IsModeOn => _capabilities.AccessibilityMode && _preferences.IsAccessibilityModeEnabled;

    public bool StartInMainList => IsModeOn && _preferences.IsAccessibilityStartInListEnabled;

    public bool FocusListAfterFolderChoice => IsModeOn && _preferences.IsAccessibilityFocusListAfterFolderEnabled;

    public bool KeepFocusAfterRemoval => IsModeOn && _preferences.IsAccessibilityKeepFocusAfterRemovalEnabled;

    public bool PaneAndItemKeys => IsModeOn && _preferences.IsAccessibilityPaneKeysEnabled;

    public bool AnnounceResults => IsModeOn && _preferences.IsAccessibilityAnnounceResultsEnabled;

    public bool ArrowKeysMoveFocusOnly => IsModeOn && _preferences.AccessibilityMailListArrowKeyBehavior == MailListArrowKeyBehavior.MoveFocusOnly;

    public bool EnterOpensMessageText => IsModeOn && _preferences.IsAccessibilityEnterOpensMessageTextEnabled;

    public bool FewerReaderTabStops => IsModeOn && _preferences.IsAccessibilityFewerReaderTabStopsEnabled;

    /// <summary>
    /// A key such as Delete acts on the item that has keyboard focus when nothing else is selected, in views where moving
    /// focus does not select (the calendar).
    /// </summary>
    public bool KeysActOnFocusedItem => IsModeOn;

    /// <summary>Whether a changed preference can change one of the effective flags.</summary>
    public static bool IsAccessibilityPreference(string propertyName) => propertyName is
        nameof(IPreferencesService.IsAccessibilityModeEnabled) or
        nameof(IPreferencesService.IsAccessibilityStartInListEnabled) or
        nameof(IPreferencesService.IsAccessibilityFocusListAfterFolderEnabled) or
        nameof(IPreferencesService.IsAccessibilityKeepFocusAfterRemovalEnabled) or
        nameof(IPreferencesService.IsAccessibilityPaneKeysEnabled) or
        nameof(IPreferencesService.IsAccessibilityAnnounceResultsEnabled) or
        nameof(IPreferencesService.AccessibilityMailListArrowKeyBehavior) or
        nameof(IPreferencesService.IsAccessibilityEnterOpensMessageTextEnabled) or
        nameof(IPreferencesService.IsAccessibilityFewerReaderTabStopsEnabled);
}
