#nullable enable
using System;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Models.Intelligence;

namespace Wino.Core.Domain.Interfaces;

/// <summary>
/// The open items briefing (docs/mail-intelligence.md): Inbox and Sent mail of the accounts with automatic Intelligence go
/// to the server one at a time in send order, and the lines it returns are kept on the device. Does nothing while
/// <see cref="BriefingOpenItemsSwitch"/> is off.
/// </summary>
public interface IBriefingOpenItemsService
{
    bool IsEnabled { get; }

    Task<BriefingOpenItemsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken = default);

    /// <summary>Closes a line by the user (Done, or Dismiss for a Good to know line or a code), or opens it again.</summary>
    Task SetLineDoneAsync(string lineId, bool done, CancellationToken cancellationToken = default);

    /// <summary>The https address of the line's web action; null when it has none or the sender check did not pass.</summary>
    Task<Uri?> GetActionAddressAsync(string lineId, CancellationToken cancellationToken = default);

    Task DismissCodeAsync(string mailKey, CancellationToken cancellationToken = default);

    /// <summary>The mail as it is in the mailbox now (a move gives it a new unique id); null when it is gone.</summary>
    Task<MailCopy?> GetMailAsync(Guid localAccountId, Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>The panel was closed: the lines it showed are no longer new.</summary>
    Task MarkSeenAsync(CancellationToken cancellationToken = default);

    /// <summary>An open To do line is new; drives the shell badge.</summary>
    Task<bool> HasNewToDoAsync(CancellationToken cancellationToken = default);
}
