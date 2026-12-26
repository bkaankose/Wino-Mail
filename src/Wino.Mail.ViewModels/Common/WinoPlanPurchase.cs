#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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

    /// <summary>The store sold the product just now; the caller refreshes what it shows.</summary>
    StorePurchased,

    /// <summary>The store account owned the product already; the caller refreshes what it shows.</summary>
    StoreAlreadyOwned,

    CheckoutOpened,

    /// <summary>Stripe needs a Wino Account and none is signed in.</summary>
    SignInRequired
}

/// <param name="IsLinkPending">The App Store sold the product, but it is not in the signed-in Wino Account yet.</param>
public sealed record WinoPlanPurchaseResult(WinoPlanPurchaseOutcome Outcome, WinoAddOnProductType Product = default, bool IsLinkPending = false)
{
    public static readonly WinoPlanPurchaseResult None = new(WinoPlanPurchaseOutcome.None);

    /// <summary>A store reports the product as owned now.</summary>
    public bool IsOwnedInStore => Outcome is WinoPlanPurchaseOutcome.StorePurchased or WinoPlanPurchaseOutcome.StoreAlreadyOwned;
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
/// Account, or Stripe Checkout for the signed-in Wino Account (Linux, the Mac outside the App Store, and by choice on
/// Windows and in the United States App Store). The one place that decides which channels a build offers.
/// </summary>
public static class WinoPlanPurchase
{
    /// <summary>
    /// The website's list prices, shown while Stripe is selected. Stripe charges the local price and taxes at checkout.
    /// Change them together with the prices on winomail.app and in Stripe.
    /// </summary>
    public static string? GetStripeListPrice(WinoAddOnProductType productType) => productType switch
    {
        WinoAddOnProductType.PLUS => "$10",
        WinoAddOnProductType.PRO => "$20",
        WinoAddOnProductType.PLUS_UPGRADE => "$10",
        _ => null
    };

    /// <summary>
    /// Shows the purchase window and buys what the user chose. <paramref name="reportStoreSuccess"/> is false when the
    /// caller thanks the user in the window after the purchase.
    /// </summary>
    public static async Task<WinoPlanPurchaseResult> OfferAsync(WinoPurchaseView view, WinoAddOnProductType productType,
        IReadOnlyList<MailAccount> accounts, WinoPlanPurchaseContext context, bool reportStoreSuccess = true)
    {
        if (!context.Capabilities.Purchases)
            return WinoPlanPurchaseResult.None;

        var choice = await context.Dialogs.ShowPurchaseWindowAsync(CreateOffer(view, productType, accounts, context)).ConfigureAwait(false);
        return choice is null
            ? WinoPlanPurchaseResult.None
            : await PurchaseAsync(choice, context, reportStoreSuccess).ConfigureAwait(false);
    }

    public static WinoPurchaseOffer CreateOffer(WinoPurchaseView view, WinoAddOnProductType productType,
        IReadOnlyList<MailAccount> accounts, WinoPlanPurchaseContext context)
        => new(view, productType, accounts,
            !context.Capabilities.LocalAi ? WinoProAiSupport.None
                : context.Capabilities.LocalAiMailInsights ? WinoProAiSupport.Full : WinoProAiSupport.AttachmentsOnly,
            GetCertainChannels(context),
            cancellationToken => GetChannelsAsync(context, cancellationToken),
            (product, channel, cancellationToken) => GetPriceAsync(product, channel, context, cancellationToken));

    /// <summary>
    /// App Store builds offer Stripe only in the United States storefront, the only one where Apple's guideline 3.1.1(a)
    /// allows a button or link to another payment without an entitlement. The storefront is read again for every window;
    /// until it is known, and when it cannot be read, the App Store is the only channel.
    /// </summary>
    private static async Task<WinoPurchaseChannels> GetChannelsAsync(WinoPlanPurchaseContext context, CancellationToken cancellationToken)
    {
        var channels = new List<UnlimitedAccountsPurchaseChannel>(GetCertainChannels(context));
        if (context.Capabilities.AppleAppStore && context.AppStore is { IsAvailable: true } appStore &&
            await appStore.IsExternalPurchaseAllowedAsync(cancellationToken).ConfigureAwait(false))
            channels.Add(UnlimitedAccountsPurchaseChannel.WinoAccount);

        var isSignedIn = false;
        try
        {
            isSignedIn = await context.Profiles.HasSignedInAccountAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // An unreadable profile counts as signed out: the button then leads to the sign-in.
            context.Logger?.CaptureException(ex, nameof(GetChannelsAsync));
        }

        return new WinoPurchaseChannels(channels, isSignedIn);
    }

    private static UnlimitedAccountsPurchaseChannel[] GetCertainChannels(WinoPlanPurchaseContext context)
        => context.Capabilities.AppleAppStore ? [UnlimitedAccountsPurchaseChannel.AppleAppStore]
            : context.Capabilities.MicrosoftStore && context.MicrosoftStore is not null
                ? [UnlimitedAccountsPurchaseChannel.MicrosoftStore, UnlimitedAccountsPurchaseChannel.WinoAccount]
                : [UnlimitedAccountsPurchaseChannel.WinoAccount];

    private static async Task<string?> GetPriceAsync(WinoAddOnProductType productType, UnlimitedAccountsPurchaseChannel channel,
        WinoPlanPurchaseContext context, CancellationToken cancellationToken)
        => channel switch
        {
            UnlimitedAccountsPurchaseChannel.AppleAppStore when context.AppStore is not null
                => await context.AppStore.GetDisplayPriceAsync(productType, cancellationToken).ConfigureAwait(false),
            UnlimitedAccountsPurchaseChannel.MicrosoftStore when context.MicrosoftStore is not null
                => await context.MicrosoftStore.GetDisplayPriceAsync(productType).ConfigureAwait(false),
            UnlimitedAccountsPurchaseChannel.WinoAccount => GetStripeListPrice(productType),
            _ => null
        };

    private static async Task<WinoPlanPurchaseResult> PurchaseAsync(WinoPurchaseChoice choice, WinoPlanPurchaseContext context, bool reportStoreSuccess)
    {
        switch (choice.Channel)
        {
            case UnlimitedAccountsPurchaseChannel.AppleAppStore when context.AppStore is not null:
                var outcome = await AppStoreAddOnPurchase.PurchaseAsync(context.AppStore, choice.Product, context.Dialogs, context.Logger, reportStoreSuccess).ConfigureAwait(false);
                return AppStoreAddOnPurchase.IsPurchased(outcome)
                    ? new WinoPlanPurchaseResult(WinoPlanPurchaseOutcome.StorePurchased, choice.Product, outcome == WinoAppStorePurchaseOutcome.PurchasedLinkPending)
                    : WinoPlanPurchaseResult.None;
            case UnlimitedAccountsPurchaseChannel.MicrosoftStore when context.MicrosoftStore is not null:
                return new WinoPlanPurchaseResult(await PurchaseFromMicrosoftStoreAsync(choice.Product, context.MicrosoftStore, context, reportStoreSuccess).ConfigureAwait(false), choice.Product);
            case UnlimitedAccountsPurchaseChannel.WinoAccount:
                return new WinoPlanPurchaseResult(await OpenCheckoutAsync(choice.Product, context).ConfigureAwait(false), choice.Product);
            default:
                return WinoPlanPurchaseResult.None;
        }
    }

    private static async Task<WinoPlanPurchaseOutcome> PurchaseFromMicrosoftStoreAsync(WinoAddOnProductType productType,
        IMicrosoftStoreService microsoftStore, WinoPlanPurchaseContext context, bool reportSuccess)
    {
        try
        {
            switch (await microsoftStore.PurchaseAsync(productType).ConfigureAwait(false))
            {
                case StorePurchaseResult.Succeeded:
                    if (reportSuccess)
                        context.Dialogs.InfoBarMessage(Translator.Info_PurchaseThankYouTitle, Translator.Info_PurchaseThankYouMessage, InfoBarMessageType.Success);
                    context.Messenger.Send(new ProEntitlementChanged());
                    return WinoPlanPurchaseOutcome.StorePurchased;
                case StorePurchaseResult.AlreadyPurchased:
                    context.Dialogs.InfoBarMessage(Translator.Info_PurchaseExistsTitle, Translator.Info_PurchaseExistsMessage, InfoBarMessageType.Warning);
                    context.Messenger.Send(new ProEntitlementChanged());
                    return WinoPlanPurchaseOutcome.StoreAlreadyOwned;
                default:
                    return WinoPlanPurchaseOutcome.None;
            }
        }
        catch (Exception ex)
        {
            context.Logger?.CaptureException(ex, nameof(PurchaseFromMicrosoftStoreAsync));
            context.Dialogs.InfoBarMessage(Translator.GeneralTitle_Error, Translator.UnlimitedAccountsPurchaseDialog_MicrosoftStorePurchaseFailed, InfoBarMessageType.Error);
            return WinoPlanPurchaseOutcome.None;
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
