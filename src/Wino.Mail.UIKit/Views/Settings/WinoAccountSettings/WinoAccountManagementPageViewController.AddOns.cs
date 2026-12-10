using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings.WinoAccountSettings;

/// <summary>
/// Plan and add-ons: the plan row, Wino Plus (usage meter, Get Plus or Unlocked), Wino Pro (Get Pro, Upgrade to Pro or
/// Unlocked), the Wino Intelligence status rows and the Store redeem card, which only exists where the platform sells
/// through a store (the App Store here).
/// Purchases go through PurchaseAddOnCommand, which asks for the channel where several exist.
/// </summary>
public sealed partial class WinoAccountManagementPageViewController
{
    /// <summary>
    /// Wino Intelligence at a glance (Windows WinoAccountIntelligenceCard): active or not and the renewal date, then
    /// "See what's included" (the Wino Intelligence page, where usage and settings live) and Get or Renew as rows.
    /// </summary>
    private UIView IntelligenceGroup()
    {
        var vm = ViewModel;
        var addOn = vm.AiPackAddOn;

        var active = SuccessPill(Translator.WinoAccount_Management_ActiveShort);
        active.AccessibilityIdentifier = "WinoAccountIntelligenceActiveBadge";
        Bind.Visible(active, addOn, nameof(addOn.IsPurchased), a => a.IsPurchased);
        var ended = NeutralPill(Translator.WinoIntelligence_Status_Ended);
        ended.AccessibilityIdentifier = "WinoAccountIntelligenceEndedBadge";
        Bind.Visible(ended, vm, nameof(vm.IsAiPackEnded), s => s.IsAiPackEnded);
        var status = Card(Translator.WinoAddOn_AI_PACK_Name, null, WinoIconGlyph.None,
            WinoLayout.HStack(8, BusySpinner(addOn, nameof(addOn.IsLoading), a => a.IsLoading), active, ended));
        status.LeadingView = new BrandIconView(WinoIconGlyph.WinoIntelligence, 20);
        status.AccessibilityIdentifier = "WinoAccountIntelligenceCard";
        Bind.Bind(vm, nameof(vm.AiPackStatusText), s => s.AiPackStatusText, text => status.Description = text);

        var included = CommandCard(Translator.WinoAccount_Management_SeeWhatsIncluded, null, WinoIconGlyph.None, vm.OpenIntelligencePageCommand);
        included.AccessibilityIdentifier = "WinoAccountIntelligenceSeeWhatsIncludedButton";
        Bind.Visible(included, vm, nameof(vm.IsAiPackNotActive), s => s.IsAiPackNotActive);
        // The store sheet states the price in the customer's currency; the app does not repeat it.
        var get = Bind.Button(Translator.WinoAccount_Management_AiPackGetButton, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, primary: true);
        get.AccessibilityIdentifier = "WinoAccountAddOnPurchaseButton";
        Bind.Visible(get, vm, nameof(vm.ShowAiPackPurchase), s => s.ShowAiPackPurchase);
        var renew = Bind.Button(Translator.WinoAccount_Management_Renew, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, primary: true);
        renew.AccessibilityIdentifier = "WinoAccountAddOnRenewButton";
        Bind.Visible(renew, vm, nameof(vm.ShowAiPackRenew), s => s.ShowAiPackRenew);

        var group = new WinoSettingsGroup();
        group.AddRange(status, included, ActionRow(get), ActionRow(renew));

        var error = Bind.Label(addOn, nameof(addOn.ErrorText), a => a.ErrorText, WinoStyle.Caption, WinoStyle.Caution, 0);
        var errorHost = WinoLayout.Insets(WinoLayout.VStack(0, error), 4, WinoSettingsStyle.CardPadding, 0, WinoSettingsStyle.CardPadding);
        Bind.Visible(errorHost, addOn, nameof(addOn.ShowErrorState), a => a.ShowErrorState);
        group.Add(errorHost);

        if (_capabilities.AppleAppStore)
        {
            // Guideline 3.1.2: the price, length, renewal and the Terms of Use and Privacy Policy links sit next to the purchase.
            var price = Bind.Label(vm, nameof(vm.AppStoreAiPackPriceText), s => s.AppStoreAiPackPriceText, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            var terms = WinoLayout.Insets(WinoLayout.VStack(4, price, AppStoreSubscriptionTerms.Create()), 6, WinoSettingsStyle.CardPadding, 0, WinoSettingsStyle.CardPadding);
            terms.Alignment = UIStackViewAlignment.Fill;
            Bind.Visible(terms, addOn, nameof(addOn.IsPurchased), a => a.IsNotPurchased);
            group.Add(terms);
        }
        return group;
    }

    /// <summary>The plan as the group's first row: "Free · 2 of 3 mail accounts", "Wino Plus", "Wino Pro" or the seat that includes it.</summary>
    private WinoSettingsRow PlanRow()
    {
        var vm = ViewModel;
        var row = InfoRow(vm.PlanText, null);
        row.AccessibilityIdentifier = "WinoAccountPlanText";
        Bind.Bind(vm, nameof(vm.PlanText), s => s.PlanText, text => row.Title = text);
        return row;
    }

    /// <summary>Wino Plus: opens its card; Unlocked at the trailing edge once Plus or Pro is owned.</summary>
    private WinoSettingsRow PlusRow()
    {
        var vm = ViewModel;
        var row = SubPageRow(Translator.WinoAddOn_PLUS_Name, null, AddPlusPage);
        row.AccessibilityIdentifier = "WinoAccountPlusRow";
        Bind.Bind(vm, nameof(vm.ShowPlusOwned), s => s.ShowPlusOwned, on => row.Value = on ? Translator.WinoAccount_Management_Unlocked : null);
        return row;
    }

    /// <summary>Wino Pro: opens its card; Unlocked at the trailing edge once Pro is owned.</summary>
    private WinoSettingsRow ProRow()
    {
        var vm = ViewModel;
        var row = SubPageRow(Translator.WinoAddOn_PRO_Name, null, AddProPage);
        row.AccessibilityIdentifier = "WinoAccountProRow";
        Bind.Bind(vm, nameof(vm.ShowProOwned), s => s.ShowProOwned, on => row.Value = on ? Translator.WinoAccount_Management_Unlocked : null);
        return row;
    }

    /// <summary>
    /// The Wino Plus page: the usage meter while the free limit applies (a full meter means no headroom, so it goes once
    /// the limit is lifted), Get Plus or Unlocked, and the subtitle with the App Store price as the footer.
    /// </summary>
    private void AddPlusPage()
    {
        var vm = ViewModel;

        var usageText = Bind.Label(vm, nameof(vm.AccountUsageText), s => s.AccountUsageText, WinoSettingsStyle.Footnote, WinoSettingsStyle.SecondaryLabel);
        var meter = new WinoBarView();
        meter.AccessibilityIdentifier = "WinoAccountPlusUsageProgressBar";
        Bind.Bind(vm, nameof(vm.AccountUsagePercentage), s => s.AccountUsagePercentage, value => meter.Value = value);
        Bind.Bind(vm, nameof(vm.AccountUsageText), s => s.AccountUsageText, text => WinoAccessibility.Label(meter, text));
        var usage = WinoLayout.VStack(6, usageText, meter);
        usage.Alignment = UIStackViewAlignment.Fill;
        var usageRow = new WinoSettingsRow(string.Empty) { Detail = usage };
        Bind.Visible(usageRow, vm.PlusAddOn, nameof(vm.PlusAddOn.IsPurchased), a => a.IsNotPurchased);

        var purchase = Bind.ActionRow(Translator.WinoPlan_GetPlus, vm.PurchaseAddOnCommand, () => vm.PlusAddOn);
        purchase.AccessibilityIdentifier = "WinoAccountPlusPurchaseButton";
        Bind.Visible(purchase, vm, nameof(vm.ShowPlusPurchase), s => s.ShowPlusPurchase);
        var owned = InfoRow(Translator.WinoAddOn_PLUS_Name, Translator.WinoAccount_Management_Unlocked);
        owned.AccessibilityIdentifier = "WinoAccountPlusOwnedBadge";
        Bind.Visible(owned, vm, nameof(vm.ShowPlusOwned), s => s.ShowPlusOwned);

        var group = AddSection(null, null, usageRow, purchase, owned);
        group.AccessibilityIdentifier = "WinoAccountPlusCard";
        BindFooter(group, nameof(vm.PlusSubtitleText), s => s.PlusSubtitleText,
            (nameof(vm.AppStoreUnlimitedAccountsPriceText), s => s.AppStoreUnlimitedAccountsPriceText, nameof(vm.ShowPlusPurchase), s => s.ShowPlusPurchase));
    }

    /// <summary>The Wino Pro page: Get Pro, or Upgrade to Pro for Plus owners, or Unlocked. A seat holder sees it included and buys nothing.</summary>
    private void AddProPage()
    {
        var vm = ViewModel;

        var purchase = Bind.ActionRow(Translator.WinoPlan_GetPro, vm.PurchaseAddOnCommand, () => vm.ProAddOn);
        purchase.AccessibilityIdentifier = "WinoAccountProPurchaseButton";
        Bind.Visible(purchase, vm, nameof(vm.ShowProPurchase), s => s.ShowProPurchase);
        var upgrade = Bind.ActionRow(Translator.WinoPlan_UpgradeToPro, vm.PurchaseAddOnCommand, () => vm.ProUpgradeAddOn);
        upgrade.AccessibilityIdentifier = "WinoAccountProUpgradeButton";
        Bind.Visible(upgrade, vm, nameof(vm.ShowProUpgrade), s => s.ShowProUpgrade);
        var owned = InfoRow(Translator.WinoAddOn_PRO_Name, Translator.WinoAccount_Management_Unlocked);
        owned.AccessibilityIdentifier = "WinoAccountProOwnedBadge";
        Bind.Visible(owned, vm, nameof(vm.ShowProOwned), s => s.ShowProOwned);

        var group = AddSection(null, null, purchase, upgrade, owned);
        group.AccessibilityIdentifier = "WinoAccountProCard";
        BindFooter(group, nameof(vm.ProSubtitleText), s => s.ProSubtitleText,
            (nameof(vm.AppStoreProPriceText), s => s.AppStoreProPriceText, nameof(vm.ShowProPurchase), s => s.ShowProPurchase),
            (nameof(vm.AppStoreProUpgradePriceText), s => s.AppStoreProUpgradePriceText, nameof(vm.ShowProUpgrade), s => s.ShowProUpgrade));
    }

    /// <summary>
    /// The group footer: the plan subtitle, then the App Store price of the purchase that shows (App Store builds only).
    /// </summary>
    private void BindFooter(WinoSettingsGroup group, string subtitleProperty, Func<WinoAccountManagementPageViewModel, string> subtitle,
        params (string PriceProperty, Func<WinoAccountManagementPageViewModel, string> Price, string VisibleProperty, Func<WinoAccountManagementPageViewModel, bool> Visible)[] prices)
    {
        var vm = ViewModel;
        void Update()
        {
            var price = _capabilities.AppleAppStore
                ? prices.Where(p => p.Visible(vm)).Select(p => p.Price(vm)).FirstOrDefault(text => !string.IsNullOrEmpty(text))
                : null;
            group.Footer = string.IsNullOrEmpty(price) ? subtitle(vm) : $"{subtitle(vm)}\n{price}";
        }
        Bind.Bind(vm, subtitleProperty, subtitle, _ => Update());
        foreach (var (priceProperty, price, visibleProperty, visible) in prices)
        {
            Bind.Bind(vm, priceProperty, price, _ => Update());
            Bind.Bind(vm, visibleProperty, visible, _ => Update());
        }
    }

    /// <summary>Redeeming a store purchase is the user's choice; the card appears only while a redeem is possible.</summary>
    private UIView StoreRedeemCard()
    {
        var vm = ViewModel;
        var redeem = Bind.Button(Translator.WinoAccount_StoreRedeem_Button, vm.RedeemStorePurchaseCommand, primary: true);
        var content = WinoLayout.HStack(16, redeem, BusySpinner(vm, nameof(vm.IsStoreRedeemInProgress), s => s.IsStoreRedeemInProgress), WinoLayout.Spacer());
        // App Store builds redeem an App Store purchase made without a Wino Account; Windows a Microsoft Store one.
        var card = _capabilities.AppleAppStore
            ? StackedCard(Translator.WinoAccount_AppStoreRedeem_Title, null, WinoIconGlyph.Apple, content)
            : StackedCard(Translator.WinoAccount_StoreRedeem_Title, null, WinoIconGlyph.MicrosoftStore, content);
        card.AccessibilityIdentifier = "WinoAccountRedeemStorePurchaseCard";
        Bind.Bind(vm, nameof(vm.StoreRedeemDescriptionText), s => s.StoreRedeemDescriptionText, text => card.Description = text);
        return Bind.Visible(card, vm, nameof(vm.ShowsStoreRedeemOffer), s => s.ShowsStoreRedeemOffer);
    }
}
