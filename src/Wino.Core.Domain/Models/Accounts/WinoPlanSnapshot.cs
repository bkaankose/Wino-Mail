#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>The user's plan from every source: the Wino Account and store purchases on this device.</summary>
/// <param name="StoreProducts">The Wino add-ons a store reports as owned on this device.</param>
public sealed record WinoPlanSnapshot(
    bool HasUnlimitedAccounts,
    bool HasPro,
    IReadOnlyList<WinoOwnedStoreProduct> StoreProducts)
{
    public static readonly WinoPlanSnapshot Free = new(false, false, Array.Empty<WinoOwnedStoreProduct>());

    public WinoPlan Plan => HasPro ? WinoPlan.Pro : HasUnlimitedAccounts ? WinoPlan.Plus : WinoPlan.Free;

    /// <summary>A Plus owner without Pro buys Pro through the upgrade (<see cref="WinoAddOnProductType.PLUS_UPGRADE"/>).</summary>
    public bool CanUpgradeToPro => HasUnlimitedAccounts && !HasPro;
}
