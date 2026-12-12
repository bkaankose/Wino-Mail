#nullable enable
using System;
using Wino.Mail.Api.Contracts.Billing;
using Wino.Mail.Api.Contracts.Common;
using Wino.Mail.Contracts.Intelligence;
using Wino.Core.Domain.Models.Organizations;

namespace Wino.Core.Domain.Models.Intelligence;

public enum WinoIntelligenceEntitlementState
{
    SignedOut,
    NoSubscription,
    Expired,
    Active,
    QuotaExhausted,
    Unavailable,
}

/// <summary>Who pays for the user's Wino Intelligence.</summary>
public enum WinoIntelligenceSource
{
    Personal,
    Organization,
}

/// <summary>Whose limit a <see cref="WinoIntelligenceEntitlementState.QuotaExhausted"/> state comes from.</summary>
public enum WinoIntelligenceQuotaReason
{
    None,
    Personal,
    Organization,
}

public sealed record WinoIntelligenceEntitlementSnapshot(
    WinoIntelligenceEntitlementState State,
    Guid? WinoAccountId,
    DateTimeOffset EvaluatedAtUtc)
{
    public bool CanAccessSurfaces => State is WinoIntelligenceEntitlementState.Active
        or WinoIntelligenceEntitlementState.QuotaExhausted;

    public bool CanConsumeQuota => State == WinoIntelligenceEntitlementState.Active;

    /// <summary>
    /// True when the state comes from a billing status the API just returned (or from a local
    /// sign-out), false when it was evaluated from the cached snapshot. Only an authoritative
    /// snapshot may remove the device result key: a stale cache is never evidence the add-on ended.
    /// </summary>
    public bool IsAuthoritative { get; init; }

    public WinoIntelligenceSource Source { get; init; }

    public WinoIntelligenceQuotaReason QuotaReason { get; init; }

    /// <summary>
    /// Why an organization limit last refused this seat in the current allowance window (<c>allowance_used</c>); null
    /// without a refusal. The usage status doesn't report it.
    /// </summary>
    public string? OrganizationLimitReason { get; init; }

    public bool IsProvidedByOrganization => Source == WinoIntelligenceSource.Organization;

    public static WinoIntelligenceEntitlementSnapshot SignedOut(DateTimeOffset now)
        => new(WinoIntelligenceEntitlementState.SignedOut, null, now) { IsAuthoritative = true };

    public static WinoIntelligenceEntitlementSnapshot Evaluate(
        Guid accountId,
        BillingStatusResultDto? billing,
        AiUsageStatusDto? usage,
        DateTimeOffset now,
        bool isFreshBilling,
        DateTimeOffset? billingFetchedAtUtc = null)
        => EvaluateState(accountId, billing, usage, now, isFreshBilling, billingFetchedAtUtc) with { IsAuthoritative = isFreshBilling };

    /// <param name="billingFetchedAtUtc">When the cached billing status was fetched.</param>
    private static WinoIntelligenceEntitlementSnapshot EvaluateState(
        Guid accountId,
        BillingStatusResultDto? billing,
        AiUsageStatusDto? usage,
        DateTimeOffset now,
        bool isFreshBilling,
        DateTimeOffset? billingFetchedAtUtc)
    {
        var aiPack = billing?.AiPack;
        if (aiPack is null)
            return new(isFreshBilling ? WinoIntelligenceEntitlementState.NoSubscription : WinoIntelligenceEntitlementState.Unavailable, accountId, now);

        var source = string.Equals(aiPack.Source, OrganizationAiPackBillingSources.Organization, StringComparison.OrdinalIgnoreCase)
            ? WinoIntelligenceSource.Organization
            : WinoIntelligenceSource.Personal;

        // An organization seat follows the organization's period; its end is not a personal subscription ending. The API
        // keeps serving the seat until its billing worker moves the period on, so an answer given after the end decides.
        var periodEnded = aiPack.CurrentPeriodEndUtc is DateTimeOffset periodEnd && periodEnd <= now
            && !(source == WinoIntelligenceSource.Organization && (isFreshBilling || billingFetchedAtUtc >= periodEnd));
        var statusExpired = string.Equals(aiPack.Status, "expired", StringComparison.OrdinalIgnoreCase);
        if (periodEnded || statusExpired)
            return new(source == WinoIntelligenceSource.Organization ? WinoIntelligenceEntitlementState.Unavailable : WinoIntelligenceEntitlementState.Expired, accountId, now) { Source = source };

        // A cached response is safe only when it carries a future period boundary.
        if (!isFreshBilling && aiPack.CurrentPeriodEndUtc is null)
            return new(WinoIntelligenceEntitlementState.Unavailable, accountId, now) { Source = source };

        if (!aiPack.HasAccess)
            return new(WinoIntelligenceEntitlementState.NoSubscription, accountId, now) { Source = source };

        var quotaExhausted = usage?.IsExhausted == true;
        return new(
            quotaExhausted ? WinoIntelligenceEntitlementState.QuotaExhausted : WinoIntelligenceEntitlementState.Active,
            accountId,
            now)
        {
            Source = source,
            QuotaReason = !quotaExhausted ? WinoIntelligenceQuotaReason.None
                : source == WinoIntelligenceSource.Organization ? WinoIntelligenceQuotaReason.Organization
                : WinoIntelligenceQuotaReason.Personal,
        };
    }
}
