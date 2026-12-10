namespace Wino.Core.Domain.Messaging.UI;

/// <summary>
/// Pro may have changed: a purchase or redeem finished, the Wino Account signed in or out, its profile changed Pro or
/// unlimited accounts, or the organization state changed them. Receivers read the plan again from <c>IWinoBillingService</c>.
/// </summary>
public sealed record ProEntitlementChanged : UIMessageBase<ProEntitlementChanged>;
