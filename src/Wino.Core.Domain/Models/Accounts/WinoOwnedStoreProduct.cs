#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>A Wino add-on a store (Microsoft Store or App Store) reports as owned on this device.</summary>
/// <param name="PurchasedUtc">When it was bought, as the store reports it: the Microsoft Store acquisition date or the App Store original purchase date. Null when the store did not say.</param>
/// <param name="IsLinkedToWinoAccount">The purchase was made for a Wino Account, so the API already knows it. Only App Store purchases report this.</param>
public sealed record WinoOwnedStoreProduct(WinoAddOnProductType ProductType, DateTimeOffset? PurchasedUtc, bool IsLinkedToWinoAccount = false);
