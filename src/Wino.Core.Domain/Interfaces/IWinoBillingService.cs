#nullable enable
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Api.Contracts.Billing;
using Wino.Mail.Api.Contracts.Common;

namespace Wino.Core.Domain.Interfaces;

public interface IWinoBillingService
{
    Task<ApiEnvelope<CheckoutSessionResultDto>> CreateCheckoutSessionAsync(
        WinoAddOnProductType productType,
        CancellationToken cancellationToken = default);

    Task<bool> OpenCheckoutAsync(WinoAddOnProductType productType, CancellationToken cancellationToken = default);

    /// <summary>Opens the Stripe Customer Portal for the signed-in Wino Account in the default browser.</summary>
    Task<bool> OpenCustomerPortalAsync(CancellationToken cancellationToken = default);

    Task<ApiEnvelope<BillingStatusResultDto>> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts Stripe Checkout for the product in the default browser. The result carries the API's error code when it
    /// refused, such as <c>BILLING_USE_UPGRADE</c> or <c>BILLING_PRODUCT_ALREADY_OWNED</c>.
    /// </summary>
    Task<WinoCheckoutStartResult> StartCheckoutAsync(WinoAddOnProductType productType, CancellationToken cancellationToken = default);

    /// <summary>The plan from the Wino Account, an organization seat and the store purchases on this device.</summary>
    Task<WinoPlanSnapshot> GetPlanAsync(CancellationToken cancellationToken = default);

    Task<bool> HasUnlimitedAccountsAsync(CancellationToken cancellationToken = default);

    /// <summary>The user has Pro: through the Wino Account, a Team or Business seat, or a store purchase on this device.</summary>
    Task<bool> HasProAsync(CancellationToken cancellationToken = default);
}
