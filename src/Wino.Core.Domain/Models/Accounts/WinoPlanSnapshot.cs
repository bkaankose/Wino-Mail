#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>The user's plan from every source: the Wino Account, an organization seat and store purchases on this device.</summary>
/// <param name="IsProFromOrganization">Pro comes only from an active Team or Business seat; nothing personal grants it.</param>
/// <param name="IsUnlimitedAccountsFromOrganization">Unlimited accounts come only from an active Team or Business seat.</param>
/// <param name="OrganizationPlanName">"Wino Team" or "Wino Business" while a seat grants something; empty otherwise.</param>
/// <param name="StoreProducts">The Wino add-ons a store reports as owned on this device.</param>
public sealed record WinoPlanSnapshot(
    bool HasUnlimitedAccounts,
    bool HasPro,
    bool IsProFromOrganization,
    bool IsUnlimitedAccountsFromOrganization,
    string OrganizationPlanName,
    IReadOnlyList<WinoOwnedStoreProduct> StoreProducts)
{
    public static readonly WinoPlanSnapshot Free = new(false, false, false, false, string.Empty, Array.Empty<WinoOwnedStoreProduct>());

    public WinoPlan Plan => HasPro ? WinoPlan.Pro : HasUnlimitedAccounts ? WinoPlan.Plus : WinoPlan.Free;

    /// <summary>A Plus owner without Pro buys Pro through the upgrade (<see cref="WinoAddOnProductType.PLUS_UPGRADE"/>).</summary>
    public bool CanUpgradeToPro => HasUnlimitedAccounts && !HasPro && !IsUnlimitedAccountsFromOrganization;
}
