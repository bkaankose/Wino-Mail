using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings.WinoAccount;

/// <summary>
/// Plan and add-ons: Wino Plus with the usage meter, Wino Pro (or the upgrade for Plus owners) and Wino Intelligence at a
/// glance. The ViewModel's Show* flags decide every buy button; the store redeem card exists only where a store exists.
/// </summary>
internal sealed partial class WinoAccountPage
{
    private IEnumerable<Gtk.Widget> AddOnRows()
    {
        yield return PlusRow();
        yield return ProRow();
        yield return IntelligenceRow();
        if (_capabilities.MicrosoftStore || _capabilities.AppleAppStore) yield return StoreRedeemRow();
    }

    private Adw.ActionRow IntelligenceRow()
    {
        var vm = ViewModel;
        var addOn = vm.AiPackAddOn;
        var row = WinoSettingsRows.Action(Translator.WinoAddOn_AI_PACK_Name, null, WinoIconGlyph.WinoIntelligence);
        Settings.Subtitle(row, vm, nameof(vm.AiPackStatusText), static s => s.AiPackStatusText);

        var loading = Settings.Visible(Adw.Spinner.New(), addOn, nameof(addOn.IsLoading), static a => a.IsLoading);
        var active = Settings.Visible(Pill(Translator.WinoAccount_Management_ActiveShort, success: true), addOn, nameof(addOn.IsPurchased), static a => a.IsPurchased);
        var ended = Settings.Visible(Pill(Translator.WinoIntelligence_Status_Ended, success: false), vm, nameof(vm.IsAiPackEnded), static s => s.IsAiPackEnded);
        var included = Settings.Button(Translator.WinoAccount_Management_SeeWhatsIncluded, vm.OpenIntelligencePageCommand);
        included.AddCssClass("flat");
        WinoA11y.Rename(included, Translator.WinoAccount_Management_SeeWhatsIncluded);
        Settings.Visible(included, vm, nameof(vm.IsAiPackNotActive), static s => s.IsAiPackNotActive);
        var purchasable = vm.IsPurchaseAvailable;
        var get = Settings.Button(Translator.WinoAccount_Management_AiPackGetButton, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, suggested: true);
        WinoA11y.Rename(get, Translator.WinoAccount_Management_AiPackGetButton);
        Settings.Visible(get, vm, nameof(vm.IsAiPackNotActive), s => s.ShowAiPackPurchase && purchasable);
        Settings.Visible(get, vm, nameof(vm.ShowAiPackPurchase), s => s.ShowAiPackPurchase && purchasable);
        var renew = Settings.Button(Translator.WinoAccount_Management_Renew, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, suggested: true);
        WinoA11y.Rename(renew, Translator.WinoAccount_Management_Renew);
        Settings.Visible(renew, vm, nameof(vm.IsAiPackEnded), s => s.ShowAiPackRenew && purchasable);
        Settings.Visible(renew, vm, nameof(vm.ShowAiPackRenew), s => s.ShowAiPackRenew && purchasable);
        var checkout = CheckoutSpinner(addOn);
        foreach (var widget in (Gtk.Widget[])[loading, checkout, active, ended, included, get, renew])
        {
            widget.SetValign(Gtk.Align.Center);
            WinoSettingsRows.Suffix(row, widget);
        }
        return row;
    }

    /// <summary>An organization provides Wino Intelligence while the member still pays for a personal AI Pack.</summary>
    private Adw.ActionRow UnusedPersonalPackRow()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(string.Empty, null, WinoIconGlyph.Info);
        Settings.Bind(vm, nameof(vm.UnusedPersonalPackText), static s => s.UnusedPersonalPackText, text => row.SetTitle(text ?? string.Empty));
        Settings.Subtitle(row, vm, nameof(vm.UnusedPersonalPackHint), static s => s.UnusedPersonalPackHint);
        var manage = Settings.Button(Translator.WinoIntelligence_ManageSubscription, vm.ManagePersonalSubscriptionCommand);
        WinoA11y.Rename(manage, Translator.WinoIntelligence_ManageSubscription);
        Settings.Visible(manage, vm, nameof(vm.CanManagePersonalSubscription), static s => s.CanManagePersonalSubscription);
        WinoSettingsRows.Suffix(row, manage);
        return Settings.Visible(row, vm, nameof(vm.HasUnusedPersonalPack), static s => s.HasUnusedPersonalPack);
    }

    private Adw.ActionRow PlusRow()
    {
        var vm = ViewModel;
        var addOn = vm.PlusAddOn;
        var row = WinoSettingsRows.Action(Translator.WinoAddOn_PLUS_Name, null, WinoIconGlyph.People);
        Settings.Subtitle(row, vm, nameof(vm.PlusSubtitleText), static s => s.PlusSubtitleText);

        var usageText = Gtk.Label.New(string.Empty);
        usageText.AddCssClass("caption");
        usageText.AddCssClass("dim-label");
        usageText.SetXalign(0);
        var meter = Gtk.LevelBar.New();
        meter.SetMinValue(0);
        meter.SetMaxValue(100);
        meter.SetSizeRequest(150, -1);
        Settings.Bind(vm, nameof(vm.AccountUsageText), static s => s.AccountUsageText, text =>
        {
            usageText.SetText(text ?? string.Empty);
            WinoA11y.Label(meter, text);
        });
        Settings.Bind(vm, nameof(vm.AccountUsagePercentage), static s => s.AccountUsagePercentage, value => meter.SetValue(Math.Clamp(value, 0, 100)));
        var usage = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        usage.Append(usageText);
        usage.Append(meter);
        Settings.Visible(usage, addOn, nameof(addOn.IsPurchased), static a => a.IsNotPurchased);

        var loading = Settings.Visible(Adw.Spinner.New(), addOn, nameof(addOn.IsLoading), static a => a.IsLoading);
        var get = Settings.Button(Translator.WinoPlan_GetPlus, vm.PurchaseAddOnCommand, () => vm.PlusAddOn);
        WinoA11y.Rename(get, Translator.WinoPlan_GetPlus);
        Settings.Visible(get, vm, nameof(vm.ShowPlusPurchase), static s => s.ShowPlusPurchase);
        var unlocked = Settings.Visible(Pill(Translator.WinoAccount_Management_Unlocked, success: true), vm, nameof(vm.ShowPlusOwned), static s => s.ShowPlusOwned);
        var checkout = CheckoutSpinner(addOn);
        foreach (var widget in (Gtk.Widget[])[usage, loading, checkout, get, unlocked])
        {
            widget.SetValign(Gtk.Align.Center);
            WinoSettingsRows.Suffix(row, widget);
        }
        return row;
    }

    /// <summary>Pro, or the upgrade for Plus owners; a seat holder sees it included and nothing to buy.</summary>
    private Adw.ActionRow ProRow()
    {
        var vm = ViewModel;
        var addOn = vm.ProAddOn;
        var upgrade = vm.ProUpgradeAddOn;
        var row = WinoSettingsRows.Action(Translator.WinoAddOn_PRO_Name, null, WinoIconGlyph.Sparkle);
        Settings.Subtitle(row, vm, nameof(vm.ProSubtitleText), static s => s.ProSubtitleText);

        var loading = Settings.Visible(Adw.Spinner.New(), addOn, nameof(addOn.IsLoading), static a => a.IsLoading);
        var get = Settings.Button(Translator.WinoPlan_GetPro, vm.PurchaseAddOnCommand, () => vm.ProAddOn, suggested: true);
        WinoA11y.Rename(get, Translator.WinoPlan_GetPro);
        Settings.Visible(get, vm, nameof(vm.ShowProPurchase), static s => s.ShowProPurchase);
        var upgradeButton = Settings.Button(Translator.WinoPlan_UpgradeToPro, vm.PurchaseAddOnCommand, () => vm.ProUpgradeAddOn, suggested: true);
        WinoA11y.Rename(upgradeButton, Translator.WinoPlan_UpgradeToPro);
        Settings.Visible(upgradeButton, vm, nameof(vm.ShowProUpgrade), static s => s.ShowProUpgrade);
        var unlocked = Settings.Visible(Pill(Translator.WinoAccount_Management_Unlocked, success: true), vm, nameof(vm.ShowProOwned), static s => s.ShowProOwned);
        foreach (var widget in (Gtk.Widget[])[loading, CheckoutSpinner(addOn), CheckoutSpinner(upgrade), get, upgradeButton, unlocked])
        {
            widget.SetValign(Gtk.Align.Center);
            WinoSettingsRows.Suffix(row, widget);
        }
        return row;
    }

    /// <summary>Shown beside the add-on whose checkout is being opened; the buy buttons are insensitive meanwhile (command state).</summary>
    private Adw.Spinner CheckoutSpinner(WinoAddOnItemViewModel addOn)
        => Settings.Visible(Adw.Spinner.New(), addOn, nameof(addOn.IsPurchaseInProgress), static a => a.IsPurchaseInProgress);

    private Adw.ActionRow StoreRedeemRow()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(Translator.WinoAccount_StoreRedeem_Title, null, WinoIconGlyph.MicrosoftStore);
        Settings.Subtitle(row, vm, nameof(vm.StoreRedeemDescriptionText), static s => s.StoreRedeemDescriptionText);
        var busy = Settings.Visible(Adw.Spinner.New(), vm, nameof(vm.IsStoreRedeemInProgress), static s => s.IsStoreRedeemInProgress);
        var redeem = Settings.Button(Translator.WinoAccount_StoreRedeem_Button, vm.RedeemStorePurchaseCommand, suggested: true);
        busy.SetValign(Gtk.Align.Center);
        redeem.SetValign(Gtk.Align.Center);
        WinoSettingsRows.Suffix(row, busy);
        WinoSettingsRows.Suffix(row, redeem);
        Settings.Visible(row, vm, nameof(vm.ShowStoreRedeemCard), static s => s.ShowsStoreRedeemOffer);
        return Settings.Visible(row, vm, nameof(vm.ShowsStoreRedeemOffer), static s => s.ShowsStoreRedeemOffer);
    }
}
