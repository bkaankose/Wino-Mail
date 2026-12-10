#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Api.Contracts.Common;

namespace Wino.Mail.ViewModels.Common;

public enum WinoPlanPurchaseOutcome
{
    None,

    /// <summary>A store reports the product as owned now; the caller refreshes what it shows.</summary>
    StorePurchased,

    CheckoutOpened,

    /// <summary>Stripe needs a Wino Account and none is signed in.</summary>
    SignInRequired
}

/// <summary>The services a plan purchase uses. Pages pass what they have; a missing store simply isn't offered.</summary>
public sealed record WinoPlanPurchaseContext(
    IMessenger Messenger,
    IPlatformCapabilities Capabilities,
    IMailDialogService Dialogs,
    IWinoBillingService Billing,
    IWinoAccountProfileService Profiles,
    IMicrosoftStoreService? MicrosoftStore,
    IWinoAppStorePurchaseService? AppStore,
    IWinoLogger? Logger);

/// <summary>
/// Buys Plus, Pro or the Pro upgrade on every page that sells them: the Microsoft Store or the App Store without a Wino
/// Account, or Stripe Checkout for the signed-in Wino Account (Linux, the Mac outside the App Store, and Windows by choice).
/// </summary>
public static class WinoPlanPurchase
{
    public static async Task<WinoPlanPurchaseOutcome> PurchaseAsync(WinoAddOnProductType productType, WinoPlanPurchaseContext context)
    {
        if (!context.Capabilities.Purchases)
            return WinoPlanPurchaseOutcome.None;

        var isMicrosoftStoreAvailable = context.Capabilities.MicrosoftStore && context.MicrosoftStore is not null;
        var isAppStoreAvailable = context.Capabilities.AppleAppStore && context.AppStore?.IsAvailable == true;

        if (isMicrosoftStoreAvailable || isAppStoreAvailable)
        {
            var channel = await SelectChannelAsync(productType, context, isAppStoreAvailable).ConfigureAwait(false);
            switch (channel)
            {
                case UnlimitedAccountsPurchaseChannel.AppleAppStore when context.AppStore is not null:
                    return await AppStoreAddOnPurchase.PurchaseAsync(context.AppStore, productType, context.Dialogs, context.Logger).ConfigureAwait(false)
                        ? WinoPlanPurchaseOutcome.StorePurchased
                        : WinoPlanPurchaseOutcome.None;
                case UnlimitedAccountsPurchaseChannel.MicrosoftStore when context.MicrosoftStore is not null:
                    return await PurchaseFromMicrosoftStoreAsync(productType, context).ConfigureAwait(false)
                        ? WinoPlanPurchaseOutcome.StorePurchased
                        : WinoPlanPurchaseOutcome.None;
                case UnlimitedAccountsPurchaseChannel.WinoAccount:
                    break;
                default:
                    return WinoPlanPurchaseOutcome.None;
            }
        }

        return await OpenCheckoutAsync(productType, context).ConfigureAwait(false);
    }

    /// <summary>
    /// App Store builds offer other channels only where Apple allows it (the United States storefront); elsewhere the
    /// App Store is the only channel and no choice is shown.
    /// </summary>
    private static async Task<UnlimitedAccountsPurchaseChannel?> SelectChannelAsync(WinoAddOnProductType productType, WinoPlanPurchaseContext context, bool isAppStoreAvailable)
    {
        if (isAppStoreAvailable && context.AppStore is not null &&
            !await context.AppStore.IsExternalPurchaseAllowedAsync().ConfigureAwait(false))
            return UnlimitedAccountsPurchaseChannel.AppleAppStore;

        return await context.Dialogs.ShowPurchaseChannelDialogAsync(productType).ConfigureAwait(false);
    }

    /// <summary>Returns true when the Microsoft Store owns the add-on for this device user and the caller should refresh.</summary>
    public static async Task<bool> PurchaseFromMicrosoftStoreAsync(WinoAddOnProductType productType, WinoPlanPurchaseContext context)
    {
        if (!context.Capabilities.MicrosoftStore || context.MicrosoftStore is null)
            return false;

        try
        {
            var purchaseResult = await context.MicrosoftStore.PurchaseAsync(productType).ConfigureAwait(false);

            if (purchaseResult == StorePurchaseResult.Succeeded)
            {
                context.Dialogs.InfoBarMessage(Translator.Info_PurchaseThankYouTitle, Translator.Info_PurchaseThankYouMessage, InfoBarMessageType.Success);
                context.Messenger.Send(new ProEntitlementChanged());
                return true;
            }

            if (purchaseResult == StorePurchaseResult.AlreadyPurchased)
            {
                context.Dialogs.InfoBarMessage(Translator.Info_PurchaseExistsTitle, Translator.Info_PurchaseExistsMessage, InfoBarMessageType.Warning);
                context.Messenger.Send(new ProEntitlementChanged());
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            context.Logger?.CaptureException(ex, nameof(PurchaseFromMicrosoftStoreAsync));
            context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Error, Translator.UnlimitedAccountsPurchaseDialog_MicrosoftStorePurchaseFailed, InfoBarMessageType.Error);
            return false;
        }
    }

    private static async Task<WinoPlanPurchaseOutcome> OpenCheckoutAsync(WinoAddOnProductType productType, WinoPlanPurchaseContext context)
    {
        WinoAccount? account;
        try
        {
            account = await context.Profiles.GetAuthenticatedAccountAsync().ConfigureAwait(false);
        }
        catch (WinoAccountApiException ex)
        {
            context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Error, WinoAccountApiErrorTranslator.Translate(ex.ErrorCode), InfoBarMessageType.Error);
            return WinoPlanPurchaseOutcome.None;
        }

        if (account is null)
        {
            context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Warning, Translator.WinoAccount_Management_CheckoutSignInRequired, InfoBarMessageType.Warning);
            return WinoPlanPurchaseOutcome.SignInRequired;
        }

        WinoCheckoutStartResult result;
        try
        {
            result = await context.Billing.StartCheckoutAsync(productType).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return WinoPlanPurchaseOutcome.None;
        }
        catch (Exception ex)
        {
            context.Logger?.CaptureException(ex, nameof(OpenCheckoutAsync));
            result = new WinoCheckoutStartResult(false);
        }

        if (result.IsOpened)
        {
            context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Info, Translator.WinoAccount_Management_CheckoutOpened, InfoBarMessageType.Information);
            return WinoPlanPurchaseOutcome.CheckoutOpened;
        }

        switch (result.ErrorCode)
        {
            case ApiErrorCodes.BillingUseUpgrade when productType != WinoAddOnProductType.PLUS_UPGRADE:
                // The account owns Plus, so the API sells Pro only as the upgrade.
                return await context.Dialogs.ShowConfirmationDialogAsync(Translator.WinoPlan_UseUpgrade_Message, Translator.WinoPlan_UpgradeToPro, Translator.WinoPlan_UpgradeToPro).ConfigureAwait(false)
                    ? await OpenCheckoutAsync(WinoAddOnProductType.PLUS_UPGRADE, context).ConfigureAwait(false)
                    : WinoPlanPurchaseOutcome.None;
            case ApiErrorCodes.BillingProductAlreadyOwned:
                context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Info, Translator.WinoPlan_Error_AlreadyOwned, InfoBarMessageType.Information);
                break;
            case ApiErrorCodes.BillingUpgradeNotAvailable:
                context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Warning,
                    await HasUnlinkedStorePlusAsync(context).ConfigureAwait(false) ? Translator.WinoPlan_Error_RedeemFirst : Translator.WinoPlan_Error_UpgradeNotAvailable,
                    InfoBarMessageType.Warning);
                break;
            case ApiErrorCodes.BillingProductRetired:
                context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Warning, Translator.WinoPlan_Error_ProductRetired, InfoBarMessageType.Warning);
                break;
            default:
                context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Error, Translator.WinoAccount_Management_PurchaseStartFailed, InfoBarMessageType.Error);
                break;
        }

        return WinoPlanPurchaseOutcome.None;
    }

    /// <summary>Plus is owned through a store purchase the Wino Account doesn't know yet, so Stripe can't sell the upgrade.</summary>
    private static async Task<bool> HasUnlinkedStorePlusAsync(WinoPlanPurchaseContext context)
    {
        try
        {
            var plan = await context.Billing.GetPlanAsync().ConfigureAwait(false);
            return plan.StoreProducts.Any(product => !product.IsLinkedToWinoAccount && WinoPlanRules.GrantsUnlimitedAccounts(product.ProductType));
        }
        catch (Exception)
        {
            return false;
        }
    }
}
