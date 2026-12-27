#nullable enable
using System;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Interfaces;

/// <summary>Unsubscribes from a stored mailing list and records the result.</summary>
public interface IMailingListUnsubscriber
{
    /// <summary>The way Wino uses for the list: one-click, then a mail, then the list's website.</summary>
    MailingListUnsubscribeRoute GetRoute(MailingListSubscription list, MailProviderType providerType);

    /// <summary>
    /// Runs the one-click request, or queues the mail to the list. Lists that need the user are left alone.
    /// </summary>
    /// <exception cref="Wino.Core.Domain.Models.AppLock.AppLockedException">The app lock refuses actions.</exception>
    Task<MailingListUnsubscribeOutcome> UnsubscribeAsync(Guid mailingListId);

    /// <summary>
    /// Queues the mail to the list, also when the list has other ways. <see cref="MailingListUnsubscribeOutcome.NeedsUser"/>
    /// when Wino cannot send it for this account.
    /// </summary>
    /// <exception cref="Wino.Core.Domain.Models.AppLock.AppLockedException">The app lock refuses actions.</exception>
    Task<MailingListUnsubscribeOutcome> UnsubscribeByEmailAsync(Guid mailingListId);
}
