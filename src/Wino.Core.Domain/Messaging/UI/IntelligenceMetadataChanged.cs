using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Messaging.UI;

/// <summary>Defines whether an intelligence change targets messages, one mailbox, or the full database.</summary>
public enum IntelligenceMetadataChangeScope
{
    Messages,
    MailboxReset,
    DatabaseReset,
}

/// <summary>
/// Notifies visible mail surfaces after committed local intelligence changes. <paramref name="IsLocalOnly"/> marks a batch
/// of the on-device model: it never changes the daily briefing, so briefing surfaces ignore it.
/// </summary>
public sealed record IntelligenceMetadataChanged(
    Guid? LocalAccountId,
    IReadOnlySet<string> RemoteMessageIds,
    IntelligenceMetadataChangeScope Scope,
    bool IsLocalOnly = false)
    : UIMessageBase<IntelligenceMetadataChanged>;
