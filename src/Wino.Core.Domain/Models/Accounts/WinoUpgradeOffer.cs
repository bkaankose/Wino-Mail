#nullable enable
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>
/// What the Upgrade dialog offers for the user's plan: Wino Plus and Wino Pro side by side. A Plus owner sees Plus as
/// owned and buys Pro through the upgrade. Pro owners are not offered the dialog.
/// </summary>
public sealed record WinoUpgradeOffer(bool IsPlusOwned)
{
    public static WinoUpgradeOffer FromPlan(WinoPlanSnapshot plan) => new(plan.HasUnlimitedAccounts && !plan.HasPro);

    public string PlusTitle => Translator.WinoAddOn_PLUS_Name;

    public string PlusDescription => IsPlusOwned
        ? Translator.WinoPlan_PlusOwnedSubtitle
        : string.Format(Translator.WinoPlan_PlusUnownedSubtitle, Constants.FreeAccountLimit);

    public bool CanBuyPlus => !IsPlusOwned;

    public string PlusButtonText => Translator.WinoPlan_GetPlus;

    public string PlusOwnedText => Translator.WinoAccount_Management_Unlocked;

    public string ProTitle => Translator.WinoAddOn_PRO_Name;

    public string ProDescription => IsPlusOwned ? Translator.WinoPlan_ProUpgradeSubtitle : Translator.WinoPlan_ProUnownedSubtitle;

    public string ProIncludesPlusText => Translator.WinoUpgradeDialog_ProIncludesPlus;

    public WinoAddOnProductType ProProduct => IsPlusOwned ? WinoAddOnProductType.PLUS_UPGRADE : WinoAddOnProductType.PRO;

    public string ProButtonText => IsPlusOwned ? Translator.WinoPlan_UpgradeToPro : Translator.WinoPlan_GetPro;
}
