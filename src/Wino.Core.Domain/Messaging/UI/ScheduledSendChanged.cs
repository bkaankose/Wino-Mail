#nullable enable
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Messaging.UI;

public enum ScheduledSendChangeReason
{
    Scheduled,
    Cancelled,
    Due,
    Sent,
    Failed
}

/// <summary>Scheduled send rows were added, changed or removed. <see cref="Rows"/> are the rows as they were stored or removed.</summary>
public record ScheduledSendChanged(ScheduledSendChangeReason Reason, List<ScheduledSend> Rows) : UIMessageBase<ScheduledSendChanged>;
