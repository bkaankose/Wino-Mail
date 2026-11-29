#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Entities.Mail;

namespace Wino.Core.Domain.Messaging.UI;

public enum MailSnoozeChangeReason
{
    /// <summary>Conversations were snoozed or got a new time; they leave the folder lists.</summary>
    Snoozed,

    /// <summary>The user took the snooze back; the conversations return to their folders.</summary>
    Unsnoozed,

    /// <summary>The time of a snooze came; the conversations return in the Back from snooze group.</summary>
    Woke,

    /// <summary>Back from snooze conversations were opened or hidden; they return to their date position.</summary>
    Cleared,

    /// <summary>A new reply ended the snooze of a conversation, which shows again where its mail is.</summary>
    Ended,

    /// <summary>The snoozed mail was moved or deleted; nothing has to come back.</summary>
    Dropped
}

/// <summary>Snooze rows were added, changed or removed. <see cref="Rows"/> are the rows as they were stored or removed.</summary>
public record MailSnoozeChanged(MailSnoozeChangeReason Reason, IReadOnlyList<MailSnooze> Rows) : UIMessageBase<MailSnoozeChanged>
{
    public IEnumerable<Guid> AccountIds
    {
        get
        {
            var seen = new HashSet<Guid>();
            foreach (var row in Rows)
            {
                if (seen.Add(row.MailAccountId))
                    yield return row.MailAccountId;
            }
        }
    }
}
