#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Messaging.UI;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Api.Contracts.Common;

namespace Wino.Services;

public sealed class WinoStorePurchaseRedeemService(
    IMessenger messenger,
    IDatabaseService databaseService,
    IWinoAccountApiClient apiClient,
    IMicrosoftStoreService storeService,
    IConfigurationService configuration,
    IPlatformCapabilities capabilities) : IWinoStorePurchaseRedeemService
{
    // Keyed by the Store user and the products offered, so a later purchase of another add-on is offered again.
    private const string HiddenKeyPrefix = "StoreRedeemHidden_";
    private const string StoreUserIdClaim = "http://schemas.microsoft.com/marketplace/2015/08/claims/key/userId";

    /// <summary>
    /// Used when the Store ID key has no readable user ID, so the redeem card still works and can still be hidden.
    /// </summary>
    internal const string UnknownStoreUserHash = "unknown";

    private readonly ILogger _logger = Log.ForContext<WinoStorePurchaseRedeemService>();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<WinoStoreRedeemCandidate?> GetRedeemCandidateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!capabilities.MicrosoftStore)
            return null;

        try
        {
            var account = await databaseService.Connection.Table<WinoAccount>().FirstOrDefaultAsync().ConfigureAwait(false);
            if (account is null)
                return null;

            var owned = await storeService.GetOwnedProductsAsync().ConfigureAwait(false);
            var products = owned
                .Where(product => (WinoPlanRules.GrantsUnlimitedAccounts(product.ProductType) && !account.IsUnlimitedAccountsEnabled) ||
                                  (WinoPlanRules.GrantsPro(product) && !account.IsProEnabled))
                .Select(product => product.ProductType)
                .Distinct()
                .ToList();
            if (products.Count == 0)
                return null;

            // Only a signed-in account and a Store purchase that would add something to it get this far.
            var ticket = await apiClient.CreateStoreCollectionsIdTicketAsync(cancellationToken).ConfigureAwait(false);
            if (!ticket.IsSuccess || ticket.Result is null)
            {
                _logger.Warning("Store service ticket was not issued. Error code: {ErrorCode}", ticket.ErrorCode);
                return null;
            }

            var storeIdKey = await storeService
                .GetCustomerCollectionsIdAsync(ticket.Result.ServiceTicket, ticket.Result.PublisherUserId)
                .ConfigureAwait(false);
            if (string.IsNullOrEmpty(storeIdKey))
            {
                _logger.Warning("The Microsoft Store returned no Store ID key.");
                return null;
            }

            var storeUserHash = GetStoreUserHash(storeIdKey);
            if (IsRedeemHidden(storeUserHash, products))
                return null;

            return new WinoStoreRedeemCandidate(storeUserHash, storeIdKey, products);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Microsoft Store redeem candidate could not be created.");
            return null;
        }
    }

    public async Task<WinoStorePurchaseRedeemOutcome> RedeemAsync(WinoStoreRedeemCandidate candidate, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();

        if (!capabilities.MicrosoftStore)
            return WinoStorePurchaseRedeemOutcome.Unavailable;

        // A second click while the first redeem runs sees the first one's result on the account.
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var redeem = await apiClient.RedeemStorePurchasesAsync(candidate.StoreIdKey, cancellationToken).ConfigureAwait(false);
            if (redeem.IsSuccess && redeem.Result is { } result &&
                candidate.Products.Any(product => (WinoPlanRules.GrantsUnlimitedAccounts(product) && result.IsUnlimitedAccountsEnabled) ||
                                                  (product is WinoAddOnProductType.PRO or WinoAddOnProductType.PLUS_UPGRADE or WinoAddOnProductType.UNLIMITED_ACCOUNTS && result.IsProEnabled)))
            {
                _logger.Information("Microsoft Store purchases {Products} were linked to the Wino Account.", string.Join(", ", candidate.Products));
                messenger.Send(new ProEntitlementChanged());
                return WinoStorePurchaseRedeemOutcome.Redeemed;
            }

            _logger.Information("Microsoft Store purchase was not redeemed. Error code: {ErrorCode}", redeem.ErrorCode);
            var outcome = redeem.ErrorCode switch
            {
                ApiErrorCodes.MicrosoftStorePurchaseAlreadyLinked => WinoStorePurchaseRedeemOutcome.AlreadyLinked,
                ApiErrorCodes.MicrosoftStorePurchaseNotFound => WinoStorePurchaseRedeemOutcome.NotOwned,
                _ => WinoStorePurchaseRedeemOutcome.Failed
            };

            // Retrying cannot change these answers for this Store user, so stop offering the redeem.
            if (outcome is WinoStorePurchaseRedeemOutcome.AlreadyLinked or WinoStorePurchaseRedeemOutcome.NotOwned)
                configuration.Set(GetHiddenKey(candidate.StoreUserHash, candidate.Products), true);

            return outcome;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Microsoft Store purchase redeem failed.");
            return WinoStorePurchaseRedeemOutcome.Failed;
        }
        finally
        {
            _gate.Release();
        }
    }

    private bool IsRedeemHidden(string storeUserHash, IReadOnlyList<WinoAddOnProductType> products)
        => configuration.Get(GetHiddenKey(storeUserHash, products), false);

    private static string GetHiddenKey(string storeUserHash, IReadOnlyList<WinoAddOnProductType> products)
        => HiddenKeyPrefix + storeUserHash + "_" + string.Join("+", products.Order());

    /// <summary>
    /// Hashes the Store user ID claim of a Store ID key. The key is a JWT; the signature is not checked
    /// here because the server validates the key. Only the hash is kept, never the Store user ID.
    /// </summary>
    internal string GetStoreUserHash(string storeIdKey)
    {
        var userId = ReadStoreUserId(storeIdKey);
        if (string.IsNullOrEmpty(userId))
        {
            _logger.Warning("The Store ID key has no readable Store user ID claim.");
            return UnknownStoreUserHash;
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId))).ToLowerInvariant();
    }

    private static string? ReadStoreUserId(string storeIdKey)
    {
        var segments = storeIdKey.Split('.');
        if (segments.Length < 2 || segments[1].Length == 0)
            return null;

        try
        {
            var payload = segments[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');

            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty(StoreUserIdClaim, out var claim) &&
                   claim.ValueKind == JsonValueKind.String
                ? claim.GetString()
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
