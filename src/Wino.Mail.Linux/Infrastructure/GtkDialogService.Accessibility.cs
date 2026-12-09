using Wino.Core.Domain;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    private const string NoWindow = "no-window";

    /// <summary>The one-time offer of Accessibility mode: true for Turn on, false for Not now or Escape, null when no window could show it.</summary>
    public async Task<bool?> ShowAccessibilityModeOfferAsync()
    {
        var answer = await PresentAsync(owner => AlertPresenter.PresentAsync(owner, new AlertRequest(
                Translator.AccessibilityMode_OfferTitle,
                Translator.AccessibilityMode_OfferMessage,
                [
                    new AlertResponse(Cancel, Translator.AccessibilityMode_OfferNotNow),
                    new AlertResponse(Primary, Translator.AccessibilityMode_OfferTurnOn, Adw.ResponseAppearance.Suggested),
                ])
            {
                CloseResponse = Cancel,
                DefaultResponse = Primary,
            }), NoWindow);
        return answer switch
        {
            NoWindow => null,
            Primary => true,
            _ => false
        };
    }
}
