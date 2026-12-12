#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>What a purchased product grants. The Wino Account API applies the same rules to linked purchases.</summary>
public static class WinoPlanRules
{
    public static bool GrantsUnlimitedAccounts(WinoAddOnProductType productType)
        => productType is WinoAddOnProductType.UNLIMITED_ACCOUNTS or WinoAddOnProductType.PLUS or WinoAddOnProductType.PRO;

    /// <summary>
    /// <c>PRO</c> and <c>PLUS_UPGRADE</c> grant Pro. Unlimited Accounts grants Pro only when it was bought before
    /// <paramref name="launchUtc"/>; before the launch moment is set every purchase counts. A purchase without a date after
    /// launch is not given Pro, because the device cannot prove when it was made; linking it to a Wino Account lets the API decide.
    /// </summary>
    public static bool GrantsPro(WinoAddOnProductType productType, DateTimeOffset? purchasedUtc, DateTimeOffset? launchUtc)
        => productType switch
        {
            WinoAddOnProductType.PRO or WinoAddOnProductType.PLUS_UPGRADE => true,
            WinoAddOnProductType.UNLIMITED_ACCOUNTS => launchUtc is not { } launch || purchasedUtc is { } purchased && purchased < launch,
            _ => false
        };

    public static bool GrantsPro(WinoOwnedStoreProduct product)
        => GrantsPro(product.ProductType, product.PurchasedUtc, WinoLaunch.ProLaunchUtc);

    /// <summary>The checkout code the Wino Account API and the App Store use for a product.</summary>
    public static string GetProductCode(WinoAddOnProductType productType)
        => productType switch
        {
            WinoAddOnProductType.AI_PACK => "AI_PACK",
            WinoAddOnProductType.UNLIMITED_ACCOUNTS => "UNLIMITED_ACCOUNTS",
            WinoAddOnProductType.PLUS => "PLUS",
            WinoAddOnProductType.PRO => "PRO",
            WinoAddOnProductType.PLUS_UPGRADE => "PLUS_UPGRADE",
            _ => throw new ArgumentOutOfRangeException(nameof(productType), productType, null)
        };

    public static WinoAddOnProductType? FromProductCode(string? code)
        => code switch
        {
            "AI_PACK" => WinoAddOnProductType.AI_PACK,
            "UNLIMITED_ACCOUNTS" => WinoAddOnProductType.UNLIMITED_ACCOUNTS,
            "PLUS" => WinoAddOnProductType.PLUS,
            "PRO" => WinoAddOnProductType.PRO,
            "PLUS_UPGRADE" => WinoAddOnProductType.PLUS_UPGRADE,
            _ => null
        };
}
