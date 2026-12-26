namespace Wino.Core.Domain.Enums;

public enum MailingListUnsubscribeRoute
{
    OneClick,
    Email,
    Website,

    /// <summary>The list takes a mail only, and Wino cannot send it for this account, so the user sends it from the composer.</summary>
    ComposeEmail
}
