#nullable enable
using System;
using SQLite;

namespace Wino.Core.Domain.Entities.Intelligence;

/// <summary>A subject of the open items briefing: the thing several mails and lines are about.</summary>
[Table("BriefingSubject")]
public sealed class BriefingSubjectRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public DateTime LastMailUtc { get; set; }
}

/// <summary>
/// One line of the open items briefing. <see cref="Text"/> is the English text the server reads back; <see cref="DisplayText"/>
/// is the same text in the app language.
/// </summary>
[Table("BriefingLine")]
public sealed class BriefingLineRow
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;

    [Indexed]
    public string SubjectId { get; set; } = string.Empty;

    public bool IsOpen { get; set; }

    /// <summary>"me", "them" or "see".</summary>
    public string Turn { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    public string DisplayText { get; set; } = string.Empty;

    /// <summary>YYYY-MM-DD or empty.</summary>
    public string Date { get; set; } = string.Empty;

    public bool Important { get; set; }

    public DateTime OpenedUtc { get; set; }

    public DateTime? EndsUtc { get; set; }

    public string OpenedBy { get; set; } = string.Empty;

    public string OpenedByName { get; set; } = string.Empty;

    public string OpenedByAddress { get; set; } = string.Empty;

    /// <summary>The <see cref="BriefingMailRow.Key"/> of the mail that opened the line.</summary>
    public string OpeningMailKey { get; set; } = string.Empty;

    public DateTime? LastChangeMailUtc { get; set; }

    public string LastChangeName { get; set; } = string.Empty;

    public string LastChangeAddress { get; set; } = string.Empty;

    public string LastChangeQuote { get; set; } = string.Empty;

    public DateTime LastActivityUtc { get; set; }

    /// <summary>"reply", "pay", "track", "checkin" or "link" for a web action; empty when the line has none.</summary>
    public string ActionKind { get; set; } = string.Empty;

    /// <summary>The https address of the line's web action, from the sender's schema.org data or the link the server chose.</summary>
    public string ActionUrl { get; set; } = string.Empty;

    public string ActionSite { get; set; } = string.Empty;

    public string ActionMailKey { get; set; } = string.Empty;

    /// <summary>Why the line is closed: "mail", "time", "me", "dismissed" or "deleted"; empty while open.</summary>
    public string ClosedBy { get; set; } = string.Empty;

    public DateTime? ClosedUtc { get; set; }

    /// <summary>Opened or changed by a mail since the panel was last closed.</summary>
    public bool IsNew { get; set; }
}

/// <summary>One change of a briefing line, oldest first.</summary>
[Table("BriefingLineHistory")]
public sealed class BriefingLineHistoryRow
{
    [PrimaryKey, AutoIncrement]
    public long Id { get; set; }

    [Indexed]
    public string LineId { get; set; } = string.Empty;

    public DateTime AtUtc { get; set; }

    public string Action { get; set; } = string.Empty;

    public string MailKey { get; set; } = string.Empty;

    public string Quote { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// A mail the briefing processed: who wrote to whom and when, its short note and its subjects. No body text: the shortlist
/// words are kept as hashes only.
/// </summary>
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

    [Indexed]
    public string ThreadId { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    /// <summary>To and Cc as "name\u001faddress" entries separated by "\u001e".</summary>
    public string Recipients { get; set; } = string.Empty;

    [Indexed]
    public DateTime TimeUtc { get; set; }

    public bool Outgoing { get; set; }

    public string Note { get; set; } = string.Empty;

    /// <summary>Comma separated subject ids.</summary>
    public string SubjectIds { get; set; } = string.Empty;

    /// <summary>Hashed shortlist words of the body and header as "hash:count" entries separated by spaces.</summary>
    public string Terms { get; set; } = string.Empty;

    /// <summary>Hashed words of the subject line, separated by spaces.</summary>
    public string SubjectTerms { get; set; } = string.Empty;

    /// <summary>Sent by a machine: a List-Unsubscribe header, bulk precedence or Auto-Submitted.</summary>
    public bool Automatic { get; set; }

    /// <summary>The sender passed DMARC for its From domain.</summary>
    public bool SenderVerified { get; set; }

    /// <summary>Values to copy (codes, tracking and order numbers) as "label\u001fvalue" entries separated by "\u001e".</summary>
    public string Values { get; set; } = string.Empty;

    /// <summary>The mail is gone from the mailbox; it stays as a note of its subject.</summary>
    public bool IsDeleted { get; set; }

    public static string BuildKey(Guid localAccountId, Guid fileId) => $"{localAccountId:N}|{fileId:N}";
}

/// <summary>A mail waiting for the briefing, taken oldest first.</summary>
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
}

/// <summary>Small values of the briefing: the backfill mark per account, the processed watermark.</summary>
[Table("BriefingState")]
public sealed class BriefingStateRow
{
    [PrimaryKey]
    public string Key { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;
}
