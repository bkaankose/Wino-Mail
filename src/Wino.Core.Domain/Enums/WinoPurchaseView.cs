namespace Wino.Core.Domain.Enums;

/// <summary>What the purchase window shows first.</summary>
public enum WinoPurchaseView
{
    /// <summary>The free account limit is reached: Wino Plus alone, with a link to <see cref="Plans"/>.</summary>
    AccountLimit,

    /// <summary>Wino Plus and Wino Pro side by side with one selection.</summary>
    Plans,

    /// <summary>One product: Plus, Pro, or the Pro upgrade of a Plus owner.</summary>
    SingleOffer
}
