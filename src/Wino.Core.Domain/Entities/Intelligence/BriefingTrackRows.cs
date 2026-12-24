#nullable enable
using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Intelligence;

/// <summary>
/// One open item of the briefing, opened by an action of a mail flow result. <see cref="ActionType"/> and
/// <see cref="ActionJson"/> keep that action as the server returned it, so the panel maps its type to a category and a
/// button without reading the mail again. Rows without an action type come from the removed briefing route and are not shown.
/// </summary>
[Table("BriefingLine")]
public sealed class BriefingLineRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;

    /// <summary>The <see cref="BriefingMailRow.ThreadId"/> of the mail that opened the item.</summary>
    [Indexed]
    public string ThreadKey { get; set; } = string.Empty;

    public bool IsOpen { get; set; }

    /// <summary>The <c>MailFlowActionTypeIds</c> id of the action that opened the item.</summary>
    public string ActionType { get; set; } = string.Empty;

    /// <summary>The opening action as JSON (a <c>MailFlowAction</c> with its type discriminator).</summary>
    public string ActionJson { get; set; } = string.Empty;

    /// <summary>The item title in the app language.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>YYYY-MM-DD or empty.</summary>
    public string Date { get; set; } = string.Empty;

    public bool Important { get; set; }

    public DateTime OpenedUtc { get; set; }

    /// <summary>The quote of the opening action.</summary>
    public string OpenedBy { get; set; } = string.Empty;

    public string OpenedByName { get; set; } = string.Empty;

    public string OpenedByAddress { get; set; } = string.Empty;

    /// <summary>The <see cref="BriefingMailRow.Key"/> of the mail that opened the item.</summary>
    public string OpeningMailKey { get; set; } = string.Empty;

    public DateTime? LastChangeMailUtc { get; set; }

    public string LastChangeName { get; set; } = string.Empty;

    public string LastChangeAddress { get; set; } = string.Empty;

    public string LastChangeQuote { get; set; } = string.Empty;

    public DateTime LastActivityUtc { get; set; }

    /// <summary>The https address of the opening action's link, resolved from the links the device sent; empty without one.</summary>
    public string ActionUrl { get; set; } = string.Empty;

    public string ActionSite { get; set; } = string.Empty;

    public string ActionMailKey { get; set; } = string.Empty;

    /// <summary>Why the item is closed: "mail", "time", "me" or "deleted"; empty while open.</summary>
    public string ClosedBy { get; set; } = string.Empty;

    public DateTime? ClosedUtc { get; set; }

    /// <summary>Opened or changed by a mail since the panel was last closed.</summary>
    public bool IsNew { get; set; }
}

/// <summary>One change of a briefing item, oldest first.</summary>
[Table("BriefingLineHistory")]
public sealed class BriefingLineHistoryRow
{
    [PrimaryKey, AutoIncrement]
    public long Id { get; set; }

    [Indexed]
    public string LineId { get; set; } = string.Empty;

    public DateTime AtUtc { get; set; }

    /// <summary>"open", "update", "close", "end", "done" or "reopen".</summary>
    public string Action { get; set; } = string.Empty;

    public string MailKey { get; set; } = string.Empty;

    public string Quote { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

/// <summary>A mail the mail flow processed: who wrote to whom and when, its note and its checked actions. No body text.</summary>
[Table("BriefingMail")]
public sealed class BriefingMailRow
{
    /// <summary>"{localAccountId:N}|{fileId:N}".</summary>
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    public Guid MailUniqueId { get; set; }

    public Guid FileId { get; set; }

    public string RemoteMessageId { get; set; } = string.Empty;

    [Indexed]
    public string ThreadId { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    /// <summary>To and Cc as "name\u001faddress" entries separated by "\u001e".</summary>
    public string Recipients { get; set; } = string.Empty;

    [Indexed]
    public DateTime TimeUtc { get; set; }

    public bool Outgoing { get; set; }

    /// <summary>The result note; sent again as a thread note of later mails.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>The result's checked actions as JSON (a list of <c>MailFlowAction</c>); empty without actions.</summary>
    public string ActionsJson { get; set; } = string.Empty;

    /// <summary>The sender passed DMARC for its From domain.</summary>
    public bool SenderVerified { get; set; }

    /// <summary>
    /// The verified https link of each action that names one, as JSON (action id to address and site); empty when no
    /// action has one. Null for mail processed before links were kept: added by the table upgrade, so those rows read null.
    /// </summary>
    public string? ActionLinksJson { get; set; }

    /// <summary>The mail is gone from the mailbox.</summary>
    public bool IsDeleted { get; set; }

    public static string BuildKey(Guid localAccountId, Guid fileId) => $"{localAccountId:N}|{fileId:N}";
}

/// <summary>A mail waiting for the mail flow. New mail goes first, oldest first; older mail from the setup's start date after it.</summary>
[Table("BriefingQueue")]
public sealed class BriefingQueueRow
{
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    [Indexed]
    public Guid LocalAccountId { get; set; }

    public Guid MailUniqueId { get; set; }

    public Guid FileId { get; set; }

    [Indexed]
    public DateTime TimeUtc { get; set; }

    public int Failures { get; set; }

    /// <summary>Older mail from the setup's start date; it waits while new mail is queued.</summary>
    public bool IsBackfill { get; set; }
}

/// <summary>Small values of the mail flow: the backfill mark per account and dismissed codes.</summary>
[Table("BriefingState")]
public sealed class BriefingStateRow
{
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}
