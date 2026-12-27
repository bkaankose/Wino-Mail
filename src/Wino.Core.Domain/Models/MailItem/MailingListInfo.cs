#nullable enable
using System;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.MailItem;

/// <summary>A mailing list with what its sender's mail on this device says about it.</summary>
/// <param name="RecentMailCount">The sender's mails of the last <see cref="RecentDays"/> days.</param>
public sealed record MailingListInfo(MailingListSubscription Subscription, int RecentMailCount, int RecentUnreadCount)
{
    public const int RecentDays = 30;

    /// <summary>Lists may need a while to stop, so mail in this period is not reported.</summary>
    public static readonly TimeSpan StopGracePeriod = TimeSpan.FromDays(3);

    public bool IsReceiving => Subscription.Status == MailingListStatus.Receiving;

    public bool IsStillSending => !IsReceiving
        && Subscription.UnsubscribedAtUtc is { } unsubscribedAt
        && Subscription.LastMailDateUtc > unsubscribedAt + StopGracePeriod;
}
