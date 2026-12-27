namespace Wino.Core.Domain.Enums;

public enum MailingListStatus
{
    Receiving,

    /// <summary>The list's server accepted the one-click request, or the user said they unsubscribed on the website.</summary>
    Unsubscribed,

    /// <summary>The mail server accepted the mail that asks the list to stop. Nobody confirmed that the list did.</summary>
    AskedByEmail
}
