#nullable enable
using System;
using System.Collections.Generic;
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

    /// <summary>Closes a line by the user (Done), or opens it again.</summary>
    Task SetLineDoneAsync(string lineId, bool done, CancellationToken cancellationToken = default);

    /// <summary>The https address of the line's web action; null when it has none or the sender check did not pass.</summary>
    Task<Uri?> GetActionAddressAsync(string lineId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The checked actions the mail flow stored for one mail, each with its verified https link; empty when the mail was
    /// not processed. Read from the device only, whether the panel switch is on or off: no request is made.
    /// </summary>
    Task<List<BriefingMailAction>> GetMailActionsAsync(Guid localAccountId, Guid fileId, CancellationToken cancellationToken = default);

    Task DismissCodeAsync(string mailKey, CancellationToken cancellationToken = default);

    /// <summary>The mail as it is in the mailbox now (a move gives it a new unique id); null when it is gone.</summary>
    Task<MailCopy?> GetMailAsync(Guid localAccountId, Guid fileId, CancellationToken cancellationToken = default);

    /// <summary>The user opened the category: its lines are no longer new. Stored, so it holds after a restart.</summary>
    Task MarkGroupSeenAsync(BriefingLineGroup group, CancellationToken cancellationToken = default);

    /// <summary><see cref="BriefingOpenItemsSnapshot.HasAnyUnseen"/> of the current snapshot; drives the shell badge.</summary>
    Task<bool> HasUnseenAsync(CancellationToken cancellationToken = default);
}
