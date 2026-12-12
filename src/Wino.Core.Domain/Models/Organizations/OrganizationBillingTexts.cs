#nullable enable
using System.Globalization;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// What the owner and admins read about an overdue invoice of a Wino Team or Wino Business organization, on the Business page and in the shell notice.
/// The website's overdue banner says the same.
/// </summary>
public static class OrganizationBillingTexts
{
    public static string OverdueMessage(OrganizationState state)
    {
        if (state.OverdueInvoice is not { } notice)
            return string.Empty;

        var message = string.Format(state.IsOwner ? Translator.Business_Billing_OverdueOwner : Translator.Business_Billing_OverdueAdmin, state.PlanDisplayName);
        return notice.DueUtc is { } due
            ? message + " " + string.Format(Translator.Business_Billing_OverdueDue, due.ToLocalTime().ToString("D", CultureInfo.CurrentCulture))
            : message;
    }

    public static string OverdueAction(OrganizationState state)
        => state.IsOwner ? Translator.Business_Billing_PayInvoice : Translator.Business_Billing_OpenBilling;
}
