using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Messaging.UI;

/// <summary>
/// A mailing list was found or its unsubscribe state changed. <see cref="EntityUpdateSource.ClientUpdated"/> means an unsubscribe
/// mail is on its way, <see cref="EntityUpdateSource.ClientReverted"/> that it was not sent.
/// </summary>
public record MailingListChanged(Guid AccountId, Guid MailingListId, MailingListStatus Status, EntityUpdateSource Source)
    : UIMessageBase<MailingListChanged>;
