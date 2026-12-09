#nullable enable
using System;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.AdvancedSearch;

/// <summary>
/// Sender verification and automation headers of one downloaded message, as stored by Advanced Search. The verdicts
/// and their domains come only from the Authentication-Results field the account's provider is trusted to have written
/// (<see cref="Accounts.MailProviderTraits.AuthenticationResultsTrust"/>); they are null when no field is trusted or the
/// trusted field is absent. The other values are the message's own headers, null when absent.
/// </summary>
public sealed record MailFacts(
    Guid AccountId,
    Guid FileId,
    MailAuthenticationVerdict? Spf,
    MailAuthenticationVerdict? Dkim,
    MailAuthenticationVerdict? Dmarc,
    string? AuthServId,
    string? SpfDomain,
    string? DkimDomain,
    string? DmarcDomain,
    string? AutoSubmitted,
    string? Precedence,
    string? AutoResponseSuppress,
    string? FeedbackId,
    string? ReturnPath,
    long RawSize);
