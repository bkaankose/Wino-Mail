namespace Wino.Core.Domain.Enums;

/// <summary>Which Authentication-Results field (RFC 8601) of a received message is believed.</summary>
public enum AuthenticationResultsTrust
{
    /// <summary>No field: the app cannot tell the receiving server's field from one the sender wrote.</summary>
    None,

    /// <summary>The topmost field, added last by the provider's receiving server.</summary>
    TopMost,

    /// <summary>The first field whose authserv-id is the provider's own (<c>MailProviderTraits.TrustedAuthServId</c>).</summary>
    AuthServId
}
