namespace Wino.Core.Domain.Enums;

public enum AliasSendCapability
{
    Unknown = 0,
    Confirmed = 1,
    Denied = 2,

    /// <summary>The server accepted the message but sent it from the account's main address instead.</summary>
    Rewritten = 3
}
