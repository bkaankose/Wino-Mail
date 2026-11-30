#nullable enable
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Messaging.UI;

public enum MailFollowUpChangeReason
{
    /// <summary>A reminder was set or got a new time, or an armed reminder was bound to its sent copy.</summary>
    Set,

    /// <summary>The user removed the reminder.</summary>
    Cancelled,

    /// <summary>Someone replied, so no reminder is needed.</summary>
    Replied,

    /// <summary>The time came without a reply; the conversation returns as a follow-up.</summary>
    Due,

    /// <summary>The message is gone, or it never reached the Sent folder by the reminder time.</summary>
    Dropped
}

/// <summary>Follow-up reminders were added, changed or removed. <see cref="Rows"/> are the rows as they were stored or removed.</summary>
public record MailFollowUpChanged(MailFollowUpChangeReason Reason, IReadOnlyList<MailFollowUpReminder> Rows) : UIMessageBase<MailFollowUpChanged>;
