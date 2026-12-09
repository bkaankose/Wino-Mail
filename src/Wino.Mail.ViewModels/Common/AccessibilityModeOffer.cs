using System;
using System.Threading.Tasks;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.Common;

/// <summary>
/// The one-time offer to turn Accessibility mode on, shown when a screen reader runs while the mode is off. It is the one
/// place outside the Accessibility page that reads the mode itself. The detector's answer is never stored, logged or sent;
/// only the user's answer is kept, so the offer is never shown again.
/// </summary>
public sealed class AccessibilityModeOffer(
    IScreenReaderDetector detector,
    IPreferencesService preferences,
    IMailDialogService dialogs,
    IPlatformCapabilities capabilities)
{
    private bool _isShowing;

    /// <summary>Call on the UI thread. Returns whether the offer was shown.</summary>
    public async Task<bool> OfferIfNeededAsync()
    {
        if (_isShowing ||
            !capabilities.AccessibilityMode ||
            preferences.IsAccessibilityModeOfferAnswered ||
            preferences.IsAccessibilityModeEnabled)
            return false;

        bool isScreenReaderActive;
        try
        {
            isScreenReaderActive = detector.IsScreenReaderActive();
        }
        catch (Exception)
        {
            return false;
        }

        if (!isScreenReaderActive)
            return false;

        _isShowing = true;
        try
        {
            var answer = await dialogs.ShowAccessibilityModeOfferAsync();
            if (answer is null)
                return true;

            preferences.IsAccessibilityModeOfferAnswered = true;

            if (answer == true)
                preferences.IsAccessibilityModeEnabled = true;

            return true;
        }
        finally
        {
            _isShowing = false;
        }
    }
}
