namespace Wino.Core.Domain.Enums;

public enum MailingListUnsubscribeOutcome
{
    Unsubscribed,

    /// <summary>The mail to the list is queued. <c>MailingListChanged</c> reports whether it was sent.</summary>
    EmailQueued,

    /// <summary>The list has no way that Wino can finish alone; nothing was sent.</summary>
    NeedsUser,

    NotAccepted
}
