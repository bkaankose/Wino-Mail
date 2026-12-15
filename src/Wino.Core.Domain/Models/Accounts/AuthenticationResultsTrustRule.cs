#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Accounts;

/// <summary>
/// The one place that decides which Authentication-Results field of a received message the account's own receiving
/// server wrote. Every other field may have been written by the sender and is never believed.
/// </summary>
public static class AuthenticationResultsTrustRule
{
    /// <summary>
    /// The index of the trusted field among the message's fields in header order (topmost first), given by their
    /// authserv-ids; -1 when none is trusted.
    /// </summary>
    public static int SelectTrusted(MailProviderTraits traits, IReadOnlyList<string> authServIds)
    {
        ArgumentNullException.ThrowIfNull(traits);
        ArgumentNullException.ThrowIfNull(authServIds);

        switch (traits.AuthenticationResultsTrust)
        {
            case AuthenticationResultsTrust.TopMost:
                return authServIds.Count > 0 ? 0 : -1;
            case AuthenticationResultsTrust.AuthServId when traits.TrustedAuthServId is { Length: > 0 } trustedId:
                for (var i = 0; i < authServIds.Count; i++)
                {
                    if (string.Equals(authServIds[i], trustedId, StringComparison.OrdinalIgnoreCase))
                        return i;
                }

                return -1;
            default:
                return -1;
        }
    }
}
