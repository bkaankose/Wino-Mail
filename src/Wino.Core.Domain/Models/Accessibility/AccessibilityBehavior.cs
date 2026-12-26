using System;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Core.Domain.Models.Accessibility;

/// <summary>
/// The effective accessibility options: an option is in effect only while the platform implements the options and the
/// option itself is on. There is no master switch; every option works on its own and its default keeps Wino as it is
/// without it, so every accessibility code path asks this class and returns at once when its flag is false.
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

    private bool IsSupported => _capabilities.AccessibilityMode;

    public bool StartInMainList => IsSupported && _preferences.IsAccessibilityStartInListEnabled;

    public bool FocusListAfterFolderChoice => IsSupported && _preferences.IsAccessibilityFocusListAfterFolderEnabled;

    public bool KeepFocusAfterRemoval => IsSupported && _preferences.IsAccessibilityKeepFocusAfterRemovalEnabled;

    public bool PaneAndItemKeys => IsSupported && _preferences.IsAccessibilityPaneKeysEnabled;

    public bool AnnounceResults => IsSupported && _preferences.IsAccessibilityAnnounceResultsEnabled;

    public bool ArrowKeysMoveFocusOnly => IsSupported && _preferences.AccessibilityMailListArrowKeyBehavior == MailListArrowKeyBehavior.MoveFocusOnly;

    public bool EnterOpensMessageText => IsSupported && _preferences.IsAccessibilityEnterOpensMessageTextEnabled;

    public bool FewerReaderTabStops => IsSupported && _preferences.IsAccessibilityFewerReaderTabStopsEnabled;

    /// <summary>
    /// A key such as Delete acts on the item that has keyboard focus when nothing else is selected, in views where moving
    /// focus does not select (the calendar). It follows the options that put focus on an item apart from the selection.
    /// </summary>
    public bool KeysActOnFocusedItem => ArrowKeysMoveFocusOnly || PaneAndItemKeys || StartInMainList || FocusListAfterFolderChoice;

    /// <summary>Whether any option differs from the behaviour Wino has without it.</summary>
    public static bool IsAnyOptionOn(IPreferencesService preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        return preferences.IsAccessibilityStartInListEnabled ||
               preferences.IsAccessibilityFocusListAfterFolderEnabled ||
               preferences.IsAccessibilityKeepFocusAfterRemovalEnabled ||
               preferences.IsAccessibilityPaneKeysEnabled ||
               preferences.IsAccessibilityAnnounceResultsEnabled ||
               preferences.AccessibilityMailListArrowKeyBehavior == MailListArrowKeyBehavior.MoveFocusOnly ||
               preferences.IsAccessibilityEnterOpensMessageTextEnabled ||
               preferences.IsAccessibilityFewerReaderTabStopsEnabled;
    }

    /// <summary>
    /// Turns every option on with the choices recommended for screen readers (the screen reader offer), or back to the
    /// behaviour Wino has without them.
    /// </summary>
    public static void SetScreenReaderOptions(IPreferencesService preferences, bool isOn)
    {
        ArgumentNullException.ThrowIfNull(preferences);

        preferences.IsAccessibilityStartInListEnabled = isOn;
        preferences.IsAccessibilityFocusListAfterFolderEnabled = isOn;
        preferences.IsAccessibilityKeepFocusAfterRemovalEnabled = isOn;
        preferences.IsAccessibilityPaneKeysEnabled = isOn;
        preferences.IsAccessibilityAnnounceResultsEnabled = isOn;
        preferences.AccessibilityMailListArrowKeyBehavior = isOn ? MailListArrowKeyBehavior.MoveFocusOnly : MailListArrowKeyBehavior.OpenMessage;
        preferences.IsAccessibilityEnterOpensMessageTextEnabled = isOn;
        preferences.IsAccessibilityFewerReaderTabStopsEnabled = isOn;
    }

    /// <summary>Whether a changed preference can change one of the effective flags.</summary>
    public static bool IsAccessibilityPreference(string propertyName) => propertyName is
        nameof(IPreferencesService.IsAccessibilityStartInListEnabled) or
        nameof(IPreferencesService.IsAccessibilityFocusListAfterFolderEnabled) or
        nameof(IPreferencesService.IsAccessibilityKeepFocusAfterRemovalEnabled) or
        nameof(IPreferencesService.IsAccessibilityPaneKeysEnabled) or
        nameof(IPreferencesService.IsAccessibilityAnnounceResultsEnabled) or
        nameof(IPreferencesService.AccessibilityMailListArrowKeyBehavior) or
        nameof(IPreferencesService.IsAccessibilityEnterOpensMessageTextEnabled) or
        nameof(IPreferencesService.IsAccessibilityFewerReaderTabStopsEnabled);
}
