#nullable enable
using System;
using System.Threading.Tasks;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.Common;

/// <summary>
/// The App Store channel for Wino add-ons on the Mac, iPhone and iPad. Every page that sells an add-on through the App Store uses it, so the outcome is reported the same way.
/// </summary>
public static class AppStoreAddOnPurchase
{
    /// <summary>The Apple Account owns the add-on now, so the caller refreshes.</summary>
    public static bool IsPurchased(WinoAppStorePurchaseOutcome outcome)
        => outcome is WinoAppStorePurchaseOutcome.Purchased or WinoAppStorePurchaseOutcome.PurchasedLinkPending;

    /// <summary>
    /// Buys the add-on and reports the outcome. A caller that thanks the user itself passes false for
    /// <paramref name="reportSuccess"/>; everything else is always reported here.
    /// </summary>
    public static async Task<WinoAppStorePurchaseOutcome> PurchaseAsync(IWinoAppStorePurchaseService appStorePurchases, WinoAddOnProductType productType,
        IDialogServiceBase dialogService, IWinoLogger? logger, bool reportSuccess = true)
    {
        if (!appStorePurchases.IsAvailable)
            return WinoAppStorePurchaseOutcome.Failed;

        WinoAppStorePurchaseOutcome outcome;
        try
        {
            outcome = await appStorePurchases.PurchaseAsync(productType).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.CaptureException(ex, nameof(AppStoreAddOnPurchase));
            outcome = WinoAppStorePurchaseOutcome.Failed;
        }

        switch (outcome)
        {
            case WinoAppStorePurchaseOutcome.Purchased when reportSuccess:
                dialogService.InfoBarMessage(Translator.Info_PurchaseThankYouTitle, Translator.Info_PurchaseThankYouMessage, InfoBarMessageType.Success);
                break;
            case WinoAppStorePurchaseOutcome.PurchasedLinkPending when reportSuccess:
                dialogService.InfoBarMessage(Translator.Info_PurchaseThankYouTitle, Translator.AppStorePurchase_LinkPending, InfoBarMessageType.Success);
                break;
            case WinoAppStorePurchaseOutcome.Pending:
                dialogService.InfoBarMessage(Translator.GeneralTitle_Info, Translator.AppStorePurchase_Pending, InfoBarMessageType.Information);
                break;
            case WinoAppStorePurchaseOutcome.SignInRequired:
                dialogService.InfoBarMessage(Translator.GeneralTitle_Warning, Translator.WinoAccount_Management_CheckoutSignInRequired, InfoBarMessageType.Warning);
                break;
            case WinoAppStorePurchaseOutcome.Failed:
                dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.AppStorePurchase_Failed, InfoBarMessageType.Error);
                break;
        }

        return outcome;
    }
}
