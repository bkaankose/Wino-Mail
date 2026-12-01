using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// Signed-in add-ons and management (design Wino Account page): the Add-ons group holds Wino Intelligence (its status as
/// the value; the page opens the Wino Intelligence page), Unlimited Accounts (Unlocked or its usage), the Store redeem row
/// where the platform sells through a store (IPlatformCapabilities.MicrosoftStore or AppleAppStore; Android v1 has
/// neither, so it is absent) and Refresh purchases. The management group holds Backup and restore where the platform
/// routes it, then Delete Wino Account, which opens the website.
/// </summary>
public sealed partial class WinoAccountManagementPageFragment
{
    internal const string IntelligenceLearnMoreUrl = "https://www.winomail.app/intelligence";

    private WinoSettingsGroup AddOnsGroup()
    {
        var vm = VM;
        var addOn = vm.AiPackAddOn;
        var unlimited = vm.UnlimitedAccountsAddOn;
        var group = new WinoSettingsGroup(Ctx, Translator.WinoAccount_Management_AddOnsSectionHeader);

        var intelligence = CommandCard(Translator.WinoAddOn_AI_PACK_Name, null, WinoIconGlyph.None, vm.OpenIntelligencePageCommand);
        void UpdateIntelligence() => intelligence.Value = addOn.IsPurchased
            ? Translator.WinoAccount_Management_ActiveShort
            : vm.IsAiPackEnded ? Translator.WinoIntelligence_Status_Ended : Translator.WinoAccount_Management_NotActiveShort;
        Bind.Bind(addOn, nameof(addOn.IsPurchased), a => a.IsPurchased, _ => UpdateIntelligence());
        Bind.Bind(vm, nameof(vm.IsAiPackEnded), s => s.IsAiPackEnded, _ => UpdateIntelligence());
        Bind.Bind(vm, nameof(vm.IsAiPackNotActive), s => s.IsAiPackNotActive, _ => UpdateIntelligence());
        UpdateIntelligence();
        group.Add(intelligence);

        var unlimitedValue = Text(string.Empty, WinoTextStyle.Description, maxLines: 1);
        void UpdateUnlimited() => unlimitedValue.Text = unlimited.IsPurchased ? Translator.WinoAccount_Management_Unlocked : vm.AccountUsageText;
        Bind.Bind(unlimited, nameof(unlimited.IsPurchased), a => a.IsPurchased, _ => UpdateUnlimited());
        Bind.Bind(vm, nameof(vm.AccountUsageText), s => s.AccountUsageText, _ => UpdateUnlimited());
        UpdateUnlimited();
        group.Add(Card(Translator.WinoAddOn_UNLIMITED_ACCOUNTS_Name, null, WinoIconGlyph.None, unlimitedValue));

        if (SellsAddOns) group.Add(StoreRedeemCard());
        group.Add(ActionCard(Translator.WinoAccount_Management_RefreshPurchases, vm.RefreshPurchasesCommand));
        return group;
    }

    private WinoSettingsGroup ManagementGroup()
    {
        var vm = VM;
        var group = new WinoSettingsGroup(Ctx, Translator.WinoAccount_Management_ManagementSectionHeader);
        if (_capabilities?.FileBackup == true)
            group.Add(CommandCard(Translator.SettingsBackupRestore_Title, Translator.WinoAccount_Management_BackupRestoreDescription_Device, WinoIconGlyph.None, vm.OpenBackupRestoreCommand));
        group.Add(CommandCard(Translator.WinoAccount_Management_DeleteAccount_Title, null, WinoIconGlyph.None, vm.OpenAccountDeletionCommand));
        group.Footer = Translator.WinoAccount_Management_DeleteAccount_Description;
        return group;
    }

    /// <summary>Redeeming a store purchase is the user's choice; the card appears only while a redeem is possible.</summary>
    private View StoreRedeemCard()
    {
        var vm = VM;
        var redeem = Bind.Button(Translator.WinoAccount_StoreRedeem_Button, vm.RedeemStorePurchaseCommand, primary: true);
        var content = Row(redeem, BusySpinner(vm, nameof(vm.IsStoreRedeemInProgress), s => s.IsStoreRedeemInProgress));
        // App Store builds redeem an App Store purchase made without a Wino Account; Windows a Microsoft Store one.
        var card = _capabilities?.AppleAppStore == true
            ? StackedCard(Translator.WinoAccount_AppStoreRedeem_Title, Translator.WinoAccount_AppStoreRedeem_Description, WinoIconGlyph.Apple, content)
            : StackedCard(Translator.WinoAccount_StoreRedeem_Title, Translator.WinoAccount_StoreRedeem_Description, WinoIconGlyph.MicrosoftStore, content);
        return Bind.Visible(card, vm, nameof(vm.ShowStoreRedeemCard), s => s.ShowStoreRedeemCard);
    }
}
