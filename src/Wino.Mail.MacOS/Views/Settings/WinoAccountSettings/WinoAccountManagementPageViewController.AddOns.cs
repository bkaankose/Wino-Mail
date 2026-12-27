using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings.WinoAccountSettings;

/// <summary>
/// Plan and add-ons: the plan line, Wino Plus (usage meter, Get Plus or Unlocked), Wino Pro (Get Pro, Upgrade to Pro or
/// Unlocked), the Wino Intelligence status row and the store redeem card, which only exists where the platform sells
/// through a store.
/// Purchases go through PurchaseAddOnCommand, which asks for the channel where several exist.
/// </summary>
public sealed partial class WinoAccountManagementPageViewController
{
    private IEnumerable<NSView> AddOnCards()
    {
        yield return PlanLine();
        yield return PlusCard();
        yield return ProCard();
        yield return IntelligenceCard();
        if (_capabilities.MicrosoftStore || _capabilities.AppleAppStore) yield return StoreRedeemCard();
    }

    /// <summary>
    /// Wino Intelligence at a glance (Windows WinoAccountIntelligenceCard): active or not and the renewal date. Usage and
    /// settings live on the Wino Intelligence page, which "See what's included" opens.
    /// </summary>
    private NSView IntelligenceCard()
    {
        var vm = ViewModel;
        var addOn = vm.AiPackAddOn;

        var active = new StatusLabelView(Translator.WinoAccount_Management_ActiveShort, StatusTone.Success);
        active.AccessibilityIdentifier = "WinoAccountIntelligenceActiveBadge";
        Bind.Visible(active, addOn, nameof(addOn.IsPurchased), a => a.IsPurchased);
        var ended = new StatusLabelView(Translator.WinoIntelligence_Status_Ended);
        ended.AccessibilityIdentifier = "WinoAccountIntelligenceEndedBadge";
        Bind.Visible(ended, vm, nameof(vm.IsAiPackEnded), s => s.IsAiPackEnded);
        var included = LinkButton(Translator.WinoAccount_Management_SeeWhatsIncluded, vm.OpenIntelligencePageCommand);
        included.SetValueForKey(new NSString("WinoAccountIntelligenceSeeWhatsIncludedButton"), new NSString("accessibilityIdentifier"));
        Bind.Visible(included, vm, nameof(vm.IsAiPackNotActive), s => s.IsAiPackNotActive);
        // Outside the App Store, Stripe Checkout states the price in the customer's own currency; the app does not repeat it.
        var get = Bind.Button(Translator.WinoAccount_Management_AiPackGetButton, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, primary: true);
        get.SetValueForKey(new NSString("WinoAccountAddOnPurchaseButton"), new NSString("accessibilityIdentifier"));
        Bind.Visible(get, vm, nameof(vm.IsAiPackNotActive), s => s.IsAiPackNotActive);
        var renew = Bind.Button(Translator.WinoAccount_Management_Renew, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, primary: true);
        renew.SetValueForKey(new NSString("WinoAccountAddOnRenewButton"), new NSString("accessibilityIdentifier"));
        Bind.Visible(renew, vm, nameof(vm.IsAiPackEnded), s => s.IsAiPackEnded);
        var controls = WinoLayout.HStack(8, BusySpinner(addOn, nameof(addOn.IsLoading), a => a.IsLoading), active, ended, included, get, renew);

        var error = Bind.Label(addOn, nameof(addOn.ErrorText), a => a.ErrorText, WinoStyle.Caption, WinoStyle.Caution, 0);
        error.Alignment = NSTextAlignment.Right;
        error.WidthAnchor.ConstraintLessThanOrEqualTo(320).Active = true;
        Bind.Visible(error, addOn, nameof(addOn.ShowErrorState), a => a.ShowErrorState);
        var side = WinoLayout.VStack(4, controls, error);
        side.Alignment = NSLayoutAttribute.Trailing;

        var card = Card(Translator.WinoAddOn_AI_PACK_Name, null, WinoIconGlyph.None, side);
        card.LeadingView = new BrandIconView(WinoIconGlyph.WinoIntelligence, 20);
        card.AccessibilityIdentifier = "WinoAccountIntelligenceCard";
        Bind.Bind(vm, nameof(vm.AiPackStatusText), s => s.AiPackStatusText, text => card.Description = text);

        if (_capabilities.AppleAppStore)
        {
            // Guideline 3.1.2: the price, length, renewal and the Terms of Use and Privacy Policy links sit next to the purchase.
            var price = Bind.Label(vm, nameof(vm.AppStoreAiPackPriceText), s => s.AppStoreAiPackPriceText, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText, 0);
            var terms = WinoLayout.VStack(6, price, AppStoreSubscriptionTerms.Create());
            terms.Alignment = NSLayoutAttribute.Leading;
            Bind.Visible(terms, addOn, nameof(addOn.IsPurchased), a => a.IsNotPurchased);
            card.BottomContent = terms;
        }
        return card;
    }

    /// <summary>The plan line above the cards: "Free · 2 of 3 mail accounts", "Wino Plus", or "Wino Pro".</summary>
    private NSView PlanLine()
    {
        var vm = ViewModel;
        var label = Bind.Label(vm, nameof(vm.PlanText), s => s.PlanText, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        label.SetValueForKey(new NSString("WinoAccountPlanText"), new NSString("accessibilityIdentifier"));
        var row = WinoLayout.HStack(0, label);
        row.EdgeInsets = new NSEdgeInsets(0, 2, 2, 2);
        return row;
    }

    /// <summary>
    /// Wino Plus, kept compact: the meter while the free limit applies (a full meter means no headroom, so it goes once
    /// the limit is lifted), then Get Plus, or Unlocked when Plus or Pro is owned.
    /// </summary>
    private NSView PlusCard()
    {
        var vm = ViewModel;
        var addOn = vm.PlusAddOn;

        var usageText = Bind.Label(vm, nameof(vm.AccountUsageText), s => s.AccountUsageText, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText);
        var meter = new WinoBarView();
        meter.AccessibilityIdentifier = "WinoAccountPlusUsageProgressBar";
        Bind.Bind(vm, nameof(vm.AccountUsagePercentage), s => s.AccountUsagePercentage, value => meter.Value = value);
        Bind.Bind(vm, nameof(vm.AccountUsageText), s => s.AccountUsageText, text => WinoAccessibility.Label(meter, text));
        var usage = WinoLayout.VStack(6, usageText, meter);
        usage.Alignment = NSLayoutAttribute.Leading;
        WinoLayout.Size(usage, 150);
        meter.WidthAnchor.ConstraintEqualTo(usage.WidthAnchor).Active = true;
        Bind.Visible(usage, addOn, nameof(addOn.IsPurchased), a => a.IsNotPurchased);

        var purchase = Bind.Button(Translator.WinoPlan_GetPlus, vm.PurchaseAddOnCommand, () => vm.PlusAddOn);
        purchase.SetValueForKey(new NSString("WinoAccountPlusPurchaseButton"), new NSString("accessibilityIdentifier"));
        Bind.Visible(purchase, vm, nameof(vm.ShowPlusPurchase), s => s.ShowPlusPurchase);
        var unlocked = new StatusLabelView(Translator.WinoAccount_Management_Unlocked, StatusTone.Success);
        unlocked.AccessibilityIdentifier = "WinoAccountPlusOwnedBadge";
        Bind.Visible(unlocked, vm, nameof(vm.ShowPlusOwned), s => s.ShowPlusOwned);

        var content = WinoLayout.HStack(16, usage, BusySpinner(addOn, nameof(addOn.IsLoading), a => a.IsLoading),
            AppStorePrice(nameof(vm.AppStoreUnlimitedAccountsPriceText), s => s.AppStoreUnlimitedAccountsPriceText, nameof(vm.ShowPlusPurchase), s => s.ShowPlusPurchase),
            purchase, unlocked);
        var card = Card(Translator.WinoAddOn_PLUS_Name, null, WinoIconGlyph.None, content);
        // Windows UnlimitedAccountsMarkBrush (amber); the lighter stop reads better on dark cards.
        card.LeadingView = new WinoIconView(WinoIconGlyph.People, 20, WinoStyle.Dynamic(WinoStyle.Hex(0xD97706), WinoStyle.Hex(0xFBBF24)));
        card.AccessibilityIdentifier = "WinoAccountPlusCard";
        Bind.Bind(vm, nameof(vm.PlusSubtitleText), s => s.PlusSubtitleText, text => card.Description = text);
        return card;
    }

    /// <summary>Wino Pro: Get Pro, or Upgrade to Pro for Plus owners, or Unlocked.</summary>
    private NSView ProCard()
    {
        var vm = ViewModel;
        var addOn = vm.ProAddOn;

        var purchase = Bind.Button(Translator.WinoPlan_GetPro, vm.PurchaseAddOnCommand, () => vm.ProAddOn, primary: true);
        purchase.SetValueForKey(new NSString("WinoAccountProPurchaseButton"), new NSString("accessibilityIdentifier"));
        Bind.Visible(purchase, vm, nameof(vm.ShowProPurchase), s => s.ShowProPurchase);
        var upgrade = Bind.Button(Translator.WinoPlan_UpgradeToPro, vm.PurchaseAddOnCommand, () => vm.ProUpgradeAddOn, primary: true);
        upgrade.SetValueForKey(new NSString("WinoAccountProUpgradeButton"), new NSString("accessibilityIdentifier"));
        Bind.Visible(upgrade, vm, nameof(vm.ShowProUpgrade), s => s.ShowProUpgrade);
        var unlocked = new StatusLabelView(Translator.WinoAccount_Management_Unlocked, StatusTone.Success);
        unlocked.AccessibilityIdentifier = "WinoAccountProOwnedBadge";
        Bind.Visible(unlocked, vm, nameof(vm.ShowProOwned), s => s.ShowProOwned);

        var content = WinoLayout.HStack(16, BusySpinner(addOn, nameof(addOn.IsLoading), a => a.IsLoading),
            AppStorePrice(nameof(vm.AppStoreProPriceText), s => s.AppStoreProPriceText, nameof(vm.ShowProPurchase), s => s.ShowProPurchase),
            AppStorePrice(nameof(vm.AppStoreProUpgradePriceText), s => s.AppStoreProUpgradePriceText, nameof(vm.ShowProUpgrade), s => s.ShowProUpgrade),
            purchase, upgrade, unlocked);
        var card = Card(Translator.WinoAddOn_PRO_Name, null, WinoIconGlyph.None, content);
        card.LeadingView = new WinoIconView(WinoIconGlyph.WinoPro, 20, WinoStyle.Accent);
        card.AccessibilityIdentifier = "WinoAccountProCard";
        Bind.Bind(vm, nameof(vm.ProSubtitleText), s => s.ProSubtitleText, text => card.Description = text);
        return card;
    }

    /// <summary>The App Store price beside a purchase button; App Store builds only, while that button shows.</summary>
    private NSView AppStorePrice(string priceProperty, Func<WinoAccountManagementPageViewModel, string> price,
        string visibleProperty, Func<WinoAccountManagementPageViewModel, bool> visible)
    {
        var vm = ViewModel;
        var label = Bind.Label(vm, priceProperty, price, NSFont.SystemFontOfSize(12), WinoStyle.SecondaryText);
        void Update() => label.Hidden = !_capabilities.AppleAppStore || !visible(vm) || string.IsNullOrEmpty(price(vm));
        Bind.Bind(vm, priceProperty, price, _ => Update());
        Bind.Bind(vm, visibleProperty, visible, _ => Update());
        return label;
    }

    /// <summary>Redeeming a store purchase is the user's choice; the card appears only while a redeem is possible and names what it found.</summary>
    private NSView StoreRedeemCard()
    {
        var vm = ViewModel;
        var redeem = Bind.Button(Translator.WinoAccount_StoreRedeem_Button, vm.RedeemStorePurchaseCommand, primary: true);
        var content = WinoLayout.HStack(16, BusySpinner(vm, nameof(vm.IsStoreRedeemInProgress), s => s.IsStoreRedeemInProgress), redeem);
        // App Store builds redeem an App Store purchase made without a Wino Account; Windows a Microsoft Store one.
        var card = _capabilities.AppleAppStore
            ? Card(Translator.WinoAccount_AppStoreRedeem_Title, null, WinoIconGlyph.Apple, content)
            : Card(Translator.WinoAccount_StoreRedeem_Title, null, WinoIconGlyph.MicrosoftStore, content);
        card.AccessibilityIdentifier = "WinoAccountRedeemStorePurchaseCard";
        Bind.Bind(vm, nameof(vm.StoreRedeemDescriptionText), s => s.StoreRedeemDescriptionText, text => card.Description = text);
        return Bind.Visible(card, vm, nameof(vm.ShowStoreRedeemCard), s => s.ShowStoreRedeemCard);
    }
}
