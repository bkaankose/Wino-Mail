#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>Where a line of the open items briefing is listed.</summary>
public enum BriefingLineGroup
{
    ToDo,
    Waiting,
    GoodToKnow,
    Done,
}

/// <summary>The one action a line offers next to Open mail.</summary>
public enum BriefingLineActionKind
{
    None,
    Reply,
    Pay,
    Track,
    CheckIn,
    CopyCode,
    AddToCalendar,
    OpenLink,
}

/// <summary>A value of a line's mails the user can copy, such as a code or a tracking number.</summary>
public sealed record BriefingCopyValue(string Label, string Value);

/// <summary>One mail of a line's subject, in send order, with its short note.</summary>
public sealed record BriefingLineMail(Guid LocalAccountId, Guid FileId, string SenderName, DateTime TimeUtc, string Note, bool Outgoing);

/// <summary>One line as the panel shows it.</summary>
/// <param name="Title">The line's text in the app language.</param>
/// <param name="SenderName">The person or company of the line: the sender of the mail that opened it.</param>
/// <param name="SenderAddress">That sender's address; empty when it is not known.</param>
/// <param name="Due">The line's date, when it has one.</param>
/// <param name="IsOverdue">An open To do or Waiting line whose date passed.</param>
/// <param name="IsNew">A mail opened or changed it since the panel was last closed.</param>
/// <param name="ClosedBy">"mail", "time", "me" or "deleted" for a Done line ("dismissed" on lines closed before Dismiss was removed); empty while open.</param>
/// <param name="ActionSite">The site of a web action, shown before the click; empty for other actions.</param>
/// <param name="ActionMailAccountId">The account of the mail the action works on (the reply or the calendar event); the mail is found by its file id.</param>
/// <param name="Mails">The mails of the line's subject, oldest first.</param>
public sealed record BriefingOpenLine(
    string Id,
    BriefingLineGroup Group,
    string Title,
    string SenderName,
    string SenderAddress,
    DateOnly? Due,
    bool IsOverdue,
    bool IsNew,
    bool Important,
    string ClosedBy,
    DateTime? ClosedUtc,
    DateTime LastActivityUtc,
    BriefingLineActionKind Action,
    string ActionSite,
    Guid ActionMailAccountId,
    Guid ActionMailFileId,
    string? Code,
    IReadOnlyList<BriefingCopyValue> Values,
    IReadOnlyList<BriefingLineMail> Mails);

/// <summary>A sign-in code that is still valid, shown above the groups.</summary>
/// <param name="MailKey">The briefing key of the mail that carries the code.</param>
public sealed record BriefingCodeCard(string MailKey, string Code, string SenderName, DateTime ValidUntilUtc);

/// <summary>Everything the panel shows. Lines are ordered within their group.</summary>
public sealed record BriefingOpenItemsSnapshot(IReadOnlyList<BriefingOpenLine> Lines, BriefingCodeCard? Code)
{
    public static BriefingOpenItemsSnapshot Empty { get; } = new(Array.Empty<BriefingOpenLine>(), null);
}
