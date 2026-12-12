using Android.Views;
using Android.Widget;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// Signed-in add-ons and management (design Wino Account page): the Plan and add-ons group holds the plan rows (see the
/// Plan partial), Wino Intelligence (its status as the value; the page opens the Wino Intelligence page), the Store redeem row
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
        var group = new WinoSettingsGroup(Ctx, Translator.WinoAccount_Management_AddOnsSectionHeader);
        AddPlanRows(group);

        var intelligence = CommandCard(Translator.WinoAddOn_AI_PACK_Name, null, WinoIconGlyph.None, vm.OpenIntelligencePageCommand);
        // An organization seat reads "Included with {organization}" (the shared status text), not Active.
        void UpdateIntelligence() => intelligence.Value = addOn.IsPurchased
            ? ProvidedByOrganization() ? vm.AiPackStatusText : Translator.WinoAccount_Management_ActiveShort
            : vm.IsAiPackEnded ? Translator.WinoIntelligence_Status_Ended : Translator.WinoAccount_Management_NotActiveShort;
        Bind.Bind(addOn, nameof(addOn.IsPurchased), a => a.IsPurchased, _ => UpdateIntelligence());
        Bind.Bind(vm, nameof(vm.IsAiPackEnded), s => s.IsAiPackEnded, _ => UpdateIntelligence());
        Bind.Bind(vm, nameof(vm.AiPackStatusText), s => s.AiPackStatusText, _ => UpdateIntelligence());
        Bind.Bind(vm, nameof(vm.IsAiPackNotActive), s => s.IsAiPackNotActive, _ => UpdateIntelligence());
        UpdateIntelligence();
        group.Add(intelligence);
        // A member who also pays for a personal AI Pack reads that it isn't used while the organization provides it.
        var unused = Card(string.Empty, null, WinoIconGlyph.None, Bind.Label(vm, nameof(vm.UnusedPersonalPackHint), s => s.UnusedPersonalPackHint, maximumLines: 4));
        Bind.Bind(vm, nameof(vm.UnusedPersonalPackText), s => s.UnusedPersonalPackText, text =>
        {
            unused.Header = text;
            unused.Visibility = string.IsNullOrEmpty(text) ? ViewStates.Gone : ViewStates.Visible;
        });
        group.Add(unused);

        if (SellsAddOns) group.Add(StoreRedeemCard());
        // A work email account buys nothing (Windows hides Refresh purchases for it).
        group.Add(Bind.Visible(ActionCard(Translator.WinoAccount_Management_RefreshPurchases, vm.RefreshPurchasesCommand), vm, nameof(vm.ShowsPurchaseOffers), s => s.ShowsPurchaseOffers));
        return group;
    }

    private static bool ProvidedByOrganization()
        => MainApplication.Services?.GetService<Wino.Core.Domain.Interfaces.IOrganizationPolicyProvider>()?.Current.ProvidesIntelligence == true;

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
