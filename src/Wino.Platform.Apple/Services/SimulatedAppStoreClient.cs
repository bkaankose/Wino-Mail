#if DEBUG
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;

namespace Wino.Platform.Apple.Services;

/// <summary>
/// Debug builds only: the App Store client with a storefront the debug bridge chooses, so the purchase window runs its
/// real channel rules for any country. While a storefront is simulated the prices are fixed, nothing is owned and every
/// purchase is cancelled; without one every call reaches the real client.
/// </summary>
public sealed class SimulatedAppStoreClient(IAppStoreClient client) : IAppStoreClient
{
    public const string UnknownStorefront = "unknown";

    /// <summary>A country code such as "USA", <see cref="UnknownStorefront"/>, or null for the real App Store.</summary>
    public static string? Storefront { get; set; }

    public event EventHandler<AppStoreTransactionInfo>? TransactionUpdated
    {
        add => client.TransactionUpdated += value;
        remove => client.TransactionUpdated -= value;
    }

    public Task<string?> GetStorefrontCountryCodeAsync() => Storefront switch
    {
        null => client.GetStorefrontCountryCodeAsync(),
        UnknownStorefront => Task.FromResult<string?>(null),
        var code => Task.FromResult<string?>(code)
    };

    public Task<Dictionary<string, string>> GetDisplayPricesAsync(IEnumerable<string> productIds) => Storefront switch
    {
        null => client.GetDisplayPricesAsync(productIds),
        UnknownStorefront => Task.FromResult(new Dictionary<string, string>()),
        var code => Task.FromResult(productIds.ToDictionary(id => id, id => Price(id, code)))
    };

    public Task<IReadOnlyList<AppStoreTransactionInfo>> GetCurrentEntitlementsAsync()
        => Storefront is null ? client.GetCurrentEntitlementsAsync() : Task.FromResult<IReadOnlyList<AppStoreTransactionInfo>>(Array.Empty<AppStoreTransactionInfo>());

    public Task<IReadOnlyList<AppStoreTransactionInfo>> GetUnfinishedTransactionsAsync()
        => Storefront is null ? client.GetUnfinishedTransactionsAsync() : Task.FromResult<IReadOnlyList<AppStoreTransactionInfo>>(Array.Empty<AppStoreTransactionInfo>());

    public Task<AppStorePurchase> PurchaseAsync(string productId, Guid? appAccountToken)
        => Storefront is null ? client.PurchaseAsync(productId, appAccountToken) : Task.FromResult(new AppStorePurchase(AppStorePurchaseStatus.Cancelled, null));

    public Task FinishAsync(ulong transactionId) => Storefront is null ? client.FinishAsync(transactionId) : Task.CompletedTask;

    public Task SyncAsync() => Storefront is null ? client.SyncAsync() : Task.CompletedTask;

    public void StartTransactionUpdates() => client.StartTransactionUpdates();

    private static string Price(string productId, string storefront) => (productId, storefront) switch
    {
        (AppStoreProductIds.Pro, "USA") => "$19.99",
        (AppStoreProductIds.Pro, _) => "22,99 €",
        (_, "USA") => "$9.99",
        _ => "11,99 €"
    };
}
#endif
