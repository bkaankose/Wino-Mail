#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>What the user chose to buy in the purchase window, and where.</summary>
public sealed record WinoPurchaseChoice(WinoAddOnProductType Product, UnlimitedAccountsPurchaseChannel Channel);

/// <summary>Where the user can pay now, in display order, and whether a Wino Account is signed in for Stripe.</summary>
public sealed record WinoPurchaseChannels(IReadOnlyList<UnlimitedAccountsPurchaseChannel> Channels, bool IsWinoAccountSignedIn);

/// <summary>
/// The purchase window's content. The window opens at once with <paramref name="InitialChannels"/>, then asks for the
/// channels and the prices.
/// </summary>
/// <param name="Product">The product of a <see cref="WinoPurchaseView.SingleOffer"/>; the first selected one otherwise.</param>
/// <param name="Accounts">The user's mail accounts, shown as provider icons.</param>
/// <param name="InitialChannels">The channels that are certain without a question to a store.</param>
/// <param name="GetPriceAsync">The formatted price of a product in a channel, or null when it is not known.</param>
public sealed record WinoPurchaseOffer(
    WinoPurchaseView View,
    WinoAddOnProductType Product,
    IReadOnlyList<MailAccount> Accounts,
    WinoProAiSupport ProAiSupport,
    IReadOnlyList<UnlimitedAccountsPurchaseChannel> InitialChannels,
    Func<CancellationToken, Task<WinoPurchaseChannels>> GetChannelsAsync,
    Func<WinoAddOnProductType, UnlimitedAccountsPurchaseChannel, CancellationToken, Task<string?>> GetPriceAsync);

/// <summary>The window after a store purchase.</summary>
/// <param name="IsLinkPending">The purchase is not in the signed-in Wino Account yet.</param>
public sealed record WinoPurchaseCompletion(WinoAddOnProductType Product, IReadOnlyList<MailAccount> Accounts, bool IsLinkPending);
