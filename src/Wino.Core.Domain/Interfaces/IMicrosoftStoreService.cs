#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Everything the app asks the Microsoft Store for: add-on licenses and purchases,
/// the rate-and-review prompt, and package updates. MSIX only.
/// </summary>
public interface IMicrosoftStoreService
{
    /// <summary>
    /// Checks whether user has the type of an add-on purchased.
    /// </summary>
    Task<bool> HasProductAsync(WinoAddOnProductType productType);

    /// <summary>
    /// The Wino add-ons the Microsoft Store account on this device owns, each with its acquisition date when the Store
    /// reports it. Empty outside the Microsoft Store and when the Store cannot be reached.
    /// </summary>
    Task<IReadOnlyList<WinoOwnedStoreProduct>> GetOwnedProductsAsync();

    /// <summary>The Store's formatted price in the user's market, or null outside the Microsoft Store and when it is not known.</summary>
    Task<string?> GetDisplayPriceAsync(WinoAddOnProductType productType) => Task.FromResult<string?>(null);

    /// <summary>
    /// Requests a purchase through the Microsoft Store account signed in on this device.
    /// </summary>
    Task<StorePurchaseResult> PurchaseAsync(WinoAddOnProductType productType);

    /// <summary>
    /// Gets a Store ID key for the Microsoft account signed in to the Store on this device,
    /// so the Wino Account API can check that account's purchases. Null when the Store returns none.
    /// </summary>
    Task<string?> GetCustomerCollectionsIdAsync(string serviceTicket, string publisherUserId);

    /// <summary>
    /// Asks the user to rate Wino once the asking threshold has passed, then opens the Store review flow.
    /// </summary>
    Task PromptRatingDialogAsync();

    /// <summary>
    /// Opens the Store review page for Wino.
    /// </summary>
    Task LaunchStorePageForReviewAsync();

    /// <summary>
    /// Whether the last availability check found a package update. Cached until the next refresh.
    /// </summary>
    bool HasAvailableUpdate { get; }

    Task<bool> RefreshAvailabilityAsync();

    /// <summary>
    /// Downloads and installs the available update. Installation closes the app and Windows relaunches it,
    /// so a true result may never be observed. False means nothing was installed.
    /// </summary>
    /// <param name="progress">Download and install progress from 0 to 100.</param>
    Task<bool> StartUpdateAsync(IProgress<double>? progress = null);
}
