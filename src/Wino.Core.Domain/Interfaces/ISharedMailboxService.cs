using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Models.SharedMailboxes;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// Adds, renames and removes the shared mailboxes of an account. Adding asks the account's server first, so a mailbox
/// is stored only when the server confirms the user can open it.
/// </summary>
public interface ISharedMailboxService
{
    Task<List<SharedMailbox>> GetSharedMailboxesAsync(Guid accountId);

    /// <param name="displayName">The name to show; empty uses the name the server reports, then the address.</param>
    Task<SharedMailboxAddResult> AddSharedMailboxAsync(Guid accountId, string address, string displayName, CancellationToken cancellationToken = default);

    Task RenameSharedMailboxAsync(Guid sharedMailboxId, string displayName);

    /// <summary>Removes the mailbox, its folders and their mail from this device. Nothing changes on the server.</summary>
    Task RemoveSharedMailboxAsync(Guid sharedMailboxId);
}
