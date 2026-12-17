#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>One tier card of the Upgrade dialog. A tier the user already has cannot be selected.</summary>
public sealed record WinoUpgradeTier(
    WinoPlan Plan,
    WinoIconGlyph Icon,
    string Title,
    string Kind,
    string[] Features,
    string? Badge,
    bool IsSelectable,
    bool IsIncluded);

/// <summary>What the user chose in the Upgrade dialog: a product to buy, the Wino Intelligence page, or nothing.</summary>
public sealed record WinoUpgradeChoice(WinoAddOnProductType? Product, bool OpensIntelligence)
{
    public static readonly WinoUpgradeChoice None = new(null, false);
    public static readonly WinoUpgradeChoice Intelligence = new(null, true);

    public static WinoUpgradeChoice Buy(WinoAddOnProductType? product) => product is null ? None : new(product, false);
}

/// <summary>
/// The Upgrade dialog for the user's plan: Free, Wino Plus and Wino Pro side by side with one selection. The next tier
/// above the current plan is selected; a Pro owner has nothing left to buy.
/// </summary>
public sealed record WinoUpgradePlans(WinoPlan CurrentPlan)
{
    public static readonly Uri LearnMoreUri = new("https://winomail.app/pro");

    public static WinoUpgradePlans FromPlan(WinoPlanSnapshot plan) => new(plan.Plan);

    public bool IsProOwned => CurrentPlan == WinoPlan.Pro;

    public WinoPlan? DefaultSelection => CurrentPlan switch
    {
        WinoPlan.Free => WinoPlan.Plus,
        WinoPlan.Plus => WinoPlan.Pro,
        _ => null
    };

    public WinoUpgradeTier[] Tiers =>
    [
        Tier(WinoPlan.Free, WinoIconGlyph.Mail, Translator.WinoPlan_Free, Translator.WinoUpgradeDialog_NoPurchaseNeeded,
            [Translator.WinoUpgradeDialog_AllFeatures, string.Format(Translator.WinoUpgradeDialog_AccountLimit, Constants.FreeAccountLimit)]),
        Tier(WinoPlan.Plus, WinoIconGlyph.People, Translator.WinoAddOn_PLUS_Name, Translator.WinoUpgradeDialog_OneTimePurchase,
            [Translator.WinoUpgradeDialog_UnlimitedAccounts, Translator.WinoUpgradeDialog_EverythingInFree]),
        Tier(WinoPlan.Pro, WinoIconGlyph.WinoPro, Translator.WinoAddOn_PRO_Name, Translator.WinoUpgradeDialog_OneTimePurchase,
            [Translator.WinoUpgradeDialog_UnlimitedAccounts, Translator.WinoUpgradeDialog_ProLocalModel, Translator.WinoUpgradeDialog_ProQuickActions, Translator.WinoUpgradeDialog_EverythingInPlus])
    ];

    /// <summary>A Plus owner buys Pro through the upgrade (<see cref="WinoAddOnProductType.PLUS_UPGRADE"/>).</summary>
    public WinoAddOnProductType? GetProduct(WinoPlan tier) => (tier, CurrentPlan) switch
    {
        (WinoPlan.Plus, WinoPlan.Free) => WinoAddOnProductType.PLUS,
        (WinoPlan.Pro, WinoPlan.Free) => WinoAddOnProductType.PRO,
        (WinoPlan.Pro, WinoPlan.Plus) => WinoAddOnProductType.PLUS_UPGRADE,
        _ => null
    };

    private WinoUpgradeTier Tier(WinoPlan plan, WinoIconGlyph icon, string title, string kind, string[] features)
        => new(plan, icon, title, kind, features,
            plan == CurrentPlan ? Translator.WinoUpgradeDialog_CurrentPlan : plan < CurrentPlan ? Translator.WinoUpgradeDialog_Included : null,
            IsSelectable: plan > CurrentPlan,
            IsIncluded: plan < CurrentPlan);
}
