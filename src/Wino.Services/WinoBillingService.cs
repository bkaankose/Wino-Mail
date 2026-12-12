#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Api.Contracts.Billing;
using Wino.Mail.Api.Contracts.Common;

namespace Wino.Services;

public sealed class WinoBillingService(
    IDatabaseService databaseService,
    IWinoAccountApiClient apiClient,
    IMicrosoftStoreService storeService,
    IExternalLauncher externalLauncher,
    IPlatformCapabilities capabilities,
    IWinoPendingCheckoutStore? pendingCheckouts = null,
    IWinoAccountSessionService? sessions = null,
    IWinoAppStorePurchaseService? appStorePurchases = null) : IWinoBillingService
{
    public Task<ApiEnvelope<CheckoutSessionResultDto>> CreateCheckoutSessionAsync(
        WinoAddOnProductType productType,
        CancellationToken cancellationToken = default)
        => apiClient.CreateCheckoutSessionAsync(WinoPlanRules.GetProductCode(productType), cancellationToken);

    public async Task<bool> OpenCheckoutAsync(WinoAddOnProductType productType, CancellationToken cancellationToken = default)
        => (await StartCheckoutAsync(productType, cancellationToken).ConfigureAwait(false)).IsOpened;

    public async Task<WinoCheckoutStartResult> StartCheckoutAsync(WinoAddOnProductType productType, CancellationToken cancellationToken = default)
    {
        var session = sessions is null ? null : await sessions.CaptureAsync(cancellationToken).ConfigureAwait(false);
        var response = await CreateCheckoutSessionAsync(productType, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccess || response.Result is null ||
            !Uri.TryCreate(response.Result.Url, UriKind.Absolute, out var checkoutUri) ||
            checkoutUri.Scheme != Uri.UriSchemeHttps)
            return new(false, response.IsSuccess ? null : response.ErrorCode);

        if (sessions is not null && (session is null || !await sessions.CommitAsync(session, () =>
        {
            pendingCheckouts?.Save(session.AccountId, productType);
            return Task.CompletedTask;
        }, cancellationToken).ConfigureAwait(false))) return new(false);

        var launched = false;
        try
        {
            launched = (await externalLauncher.LaunchUriAsync(checkoutUri, cancellationToken).ConfigureAwait(false)).IsSuccess;
            return new(launched);
        }
        finally
        {
            if (!launched && session is not null)
                pendingCheckouts?.Clear(session.AccountId);
        }
    }

    public async Task<bool> OpenCustomerPortalAsync(CancellationToken cancellationToken = default)
    {
        var response = await apiClient.CreateCustomerPortalSessionAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccess || response.Result is null ||
            !Uri.TryCreate(response.Result.Url, UriKind.Absolute, out var portalUri) ||
            portalUri.Scheme != Uri.UriSchemeHttps)
            return false;

        return (await externalLauncher.LaunchUriAsync(portalUri, cancellationToken).ConfigureAwait(false)).IsSuccess;
    }

    public Task<ApiEnvelope<BillingStatusResultDto>> GetStatusAsync(CancellationToken cancellationToken = default)
        => apiClient.GetBillingStatusAsync(cancellationToken);

    public async Task<bool> HasUnlimitedAccountsAsync(CancellationToken cancellationToken = default)
        => (await GetPlanAsync(cancellationToken).ConfigureAwait(false)).HasUnlimitedAccounts;

    public async Task<bool> HasProAsync(CancellationToken cancellationToken = default)
        => (await GetPlanAsync(cancellationToken).ConfigureAwait(false)).HasPro;

    public async Task<WinoPlanSnapshot> GetPlanAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The local AI entitlement is first checked by a startup initializer, which runs before the runtime opens the database.
        await databaseService.InitializeAsync().ConfigureAwait(false);
        var account = await databaseService.Connection.Table<WinoAccount>().FirstOrDefaultAsync().ConfigureAwait(false);

        var storeProducts = await GetStoreProductsAsync(cancellationToken).ConfigureAwait(false);
        var hasPro = account?.IsProEnabled == true || storeProducts.Any(WinoPlanRules.GrantsPro);
        var hasUnlimited = hasPro || account?.IsUnlimitedAccountsEnabled == true ||
            storeProducts.Any(product => WinoPlanRules.GrantsUnlimitedAccounts(product.ProductType));

        return new WinoPlanSnapshot(
            HasUnlimitedAccounts: hasUnlimited,
            HasPro: hasPro,
            StoreProducts: storeProducts);
    }

    private async Task<IReadOnlyList<WinoOwnedStoreProduct>> GetStoreProductsAsync(CancellationToken cancellationToken)
    {
        var products = new List<WinoOwnedStoreProduct>();
        try
        {
            if (capabilities.MicrosoftStore)
                products.AddRange(await storeService.GetOwnedProductsAsync().ConfigureAwait(false));

            if (appStorePurchases?.IsAvailable == true)
                products.AddRange(await appStorePurchases.GetOwnedProductsAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Store purchases could not be read for the plan.");
        }

        return products;
    }
}
