#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;

namespace Wino.Core.Domain.Interfaces;

public enum SenderBlockOutcome
{
    Blocked,
    AlreadyBlocked,
    Enabled
}

/// <summary>Where a block of the account would move mail, and whether a server rule carries it.</summary>
public sealed record SenderBlockTarget(MailItemFolder Inbox, MailItemFolder Deleted, bool RunsOnServer);

public sealed record SenderBlockResult(SenderBlockOutcome Outcome, bool RunsOnServer);

/// <summary>
/// Blocks a sender with a filter that moves their new Inbox mail to Deleted: a server rule when the account's provider
/// filters are already connected, otherwise a filter Wino runs during synchronization. It never asks for consent.
/// </summary>
public interface ISenderBlockService
{
    /// <summary>Reloads the blocked senders of every account into memory.</summary>
    Task RefreshAsync();

    /// <summary>From memory; false before <see cref="RefreshAsync"/>.</summary>
    bool IsBlocked(Guid accountId, string? address);

    /// <summary>The block filter of the address, enabled or not; null when there is none.</summary>
    Task<MailFilter?> GetBlockAsync(Guid accountId, string address);

    /// <summary>The folders a block uses. Throws UnavailableSpecialFolderException when Inbox or Deleted is missing.</summary>
    Task<SenderBlockTarget> GetTargetAsync(MailAccount account);

    Task<SenderBlockResult> BlockAsync(MailAccount account, string address);

    Task UnblockAsync(MailAccount account, string address);

    /// <summary>The unique ids of the sender's mails in the account's Inbox.</summary>
    Task<IReadOnlyList<Guid>> GetInboxMailIdsFromAsync(MailAccount account, string address);
}
