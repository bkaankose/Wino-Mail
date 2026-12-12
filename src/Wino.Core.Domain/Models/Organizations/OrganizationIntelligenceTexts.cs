#nullable enable
using System;
using Wino.Mail.Api.Contracts.Billing;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// What a member reads about the Wino Intelligence their organization's plan includes. An organization seat never says
/// "resets on your renewal date": the member has no renewal, the allowance starts again every month.
/// </summary>
public static class OrganizationIntelligenceTexts
{
    public static bool IsLimitReached(string? errorCode)
        => string.Equals(errorCode, OrganizationApiErrorCodes.AiOrganizationLimitReached, StringComparison.Ordinal);

    /// <summary>
    /// The reason in the <see cref="OrganizationApiErrorCodes.ErrorReasonHeader"/> header, or named in an error message
    /// where the header doesn't reach the app (stream and socket frames).
    /// </summary>
    public static string? ParseReason(string? text)
        => !string.IsNullOrWhiteSpace(text) && text.Contains(OrganizationAiLimitReasons.AllowanceUsed, StringComparison.OrdinalIgnoreCase)
            ? OrganizationAiLimitReasons.AllowanceUsed
            : null;

    /// <summary>The member used this month's allowance the organization's plan includes.</summary>
    /// <param name="allowanceResetsUtc">When the next monthly window starts; null when the app doesn't know it.</param>
    public static string AllowanceUsedUp(DateTimeOffset? allowanceResetsUtc)
        => allowanceResetsUtc is DateTimeOffset resets
            ? string.Format(Translator.Business_Intelligence_MonthlyAllowanceUsed, resets.LocalDateTime)
            : Translator.Business_Intelligence_MonthlyAllowanceUsedNoDate;

    public static string IncludedWith(string? organizationName)
        => string.IsNullOrWhiteSpace(organizationName)
            ? Translator.Business_Intelligence_IncludedWithUnnamed
            : string.Format(Translator.Business_Intelligence_IncludedWith, organizationName);

    public static string ProvidedBy(string? organizationName)
        => string.IsNullOrWhiteSpace(organizationName)
            ? Translator.Business_Intelligence_ProvidedByUnnamed
            : string.Format(Translator.Business_Intelligence_ProvidedBy, organizationName);

    public static string PersonalPackNotUsed(string? organizationName)
        => string.IsNullOrWhiteSpace(organizationName)
            ? Translator.Business_Intelligence_PersonalPackNotUsedUnnamed
            : string.Format(Translator.Business_Intelligence_PersonalPackNotUsed, organizationName);

    public static bool IsAppStorePack(string? personalPackSource)
        => string.Equals(personalPackSource, AiPackBillingSources.AppStore, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where the member manages the personal AI Pack the seat replaces. The Stripe portal can't manage an App Store
    /// subscription; App Store builds name no other place to pay.
    /// </summary>
    public static string PersonalPackManageHint(string? personalPackSource, bool canManageHere, bool appleAppStorePlatform)
    {
        if (IsAppStorePack(personalPackSource))
            return Translator.Business_Intelligence_PersonalPackAppStore;

        if (canManageHere)
            return Translator.Business_Intelligence_PersonalPackManageHere;

        return appleAppStorePlatform ? string.Empty : Translator.Business_Intelligence_PersonalPackWinoAccount;
    }
}
