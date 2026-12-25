#nullable enable
using System;
using System.Collections.Generic;
using Wino.Mail.Contracts.Flow;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>Where a line of the open items briefing is listed.</summary>
public enum BriefingLineGroup
{
    ToDo,
    Waiting,
    GoodToKnow,
    Done,
}

/// <summary>The one button an item offers; <see cref="MailFlowActionMap"/> picks it from the item's action type.</summary>
public enum BriefingLineActionKind
{
    None,
    Reply,
    Pay,
    Track,
    CheckIn,
    CopyCode,
    AddToCalendar,
}

/// <summary>A typed field of an item's action the user can copy.</summary>
public enum BriefingCopyValueKind
{
    TrackingNumber,
    OrderNumber,
    BookingReference,
}

/// <summary>A value of an item's action the user can copy, such as a tracking number.</summary>
public sealed record BriefingCopyValue(BriefingCopyValueKind Kind, string Value);

/// <summary>One mail of a line's subject, in send order, with its short note.</summary>
public sealed record BriefingLineMail(Guid LocalAccountId, Guid FileId, string SenderName, DateTime TimeUtc, string Note, bool Outgoing);

/// <summary>One item as the panel shows it.</summary>
/// <param name="Type">The type of the action that opened the item; it decides <paramref name="Group"/> and <paramref name="Action"/>.</param>
/// <param name="Source">The action as the server returned it, with its typed fields.</param>
/// <param name="Title">The item's title in the app language.</param>
/// <param name="SenderName">The person or company of the line: the sender of the mail that opened it.</param>
/// <param name="SenderAddress">That sender's address; empty when it is not known.</param>
/// <param name="Due">The line's date, when it has one.</param>
/// <param name="IsOverdue">An open To do or Waiting line whose date passed.</param>
/// <param name="IsNew">A mail opened or changed it since its category was last opened.</param>
/// <param name="ClosedBy">"mail", "time", "me" or "deleted" for a Done line ("dismissed" on lines closed before Dismiss was removed); empty while open.</param>
/// <param name="ActionSite">The site of the link of Pay, Track or Check in, shown before the click; empty without a link.</param>
/// <param name="ActionMailAccountId">The account of the mail the action works on (the reply or the calendar event); the mail is found by its file id.</param>
/// <param name="Mails">The mails of the line's subject, oldest first.</param>
public sealed record BriefingOpenLine(
    string Id,
    MailFlowActionType Type,
    MailFlowAction Source,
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
    IReadOnlyList<BriefingCopyValue> Values,
    IReadOnlyList<BriefingLineMail> Mails)
{
    /// <summary>The time the card shows when it has no due date, and the order of lines without one: the closing time in Done, else the last mail's time.</summary>
    public DateTime ShownTimeUtc => Group == BriefingLineGroup.Done
        ? ClosedUtc ?? LastActivityUtc
        : Mails.Count > 0 ? Mails[^1].TimeUtc : LastActivityUtc;
}

/// <summary>A one-time code of a <see cref="MailFlowActionType.OneTimeCode"/> action that is still valid, shown above the groups.</summary>
/// <param name="MailKey">The briefing key of the mail that carries the code.</param>
public sealed record BriefingCodeCard(string MailKey, string Code, string SenderName, DateTime ValidUntilUtc);

/// <summary>Everything the panel shows. Lines are ordered within their group.</summary>
public sealed record BriefingOpenItemsSnapshot(IReadOnlyList<BriefingOpenLine> Lines, BriefingCodeCard? Code)
{
    public static BriefingOpenItemsSnapshot Empty { get; } = new(Array.Empty<BriefingOpenLine>(), null);

    /// <summary>To do, Waiting and Good to know carry an unseen mark; Done never does.</summary>
    public static bool MarksUnseen(BriefingLineGroup group) => group != BriefingLineGroup.Done;

    /// <summary>The category's dot in the panel.</summary>
    public bool HasUnseen(BriefingLineGroup group)
    {
        if (!MarksUnseen(group))
            return false;

        foreach (var line in Lines)
        {
            if (line.Group == group && line.IsNew)
                return true;
        }

        return false;
    }

    /// <summary>The badge of the title bar button: shown exactly when a category shows its dot.</summary>
    public bool HasAnyUnseen
        => HasUnseen(BriefingLineGroup.ToDo) || HasUnseen(BriefingLineGroup.Waiting) || HasUnseen(BriefingLineGroup.GoodToKnow);

    public int CountOf(BriefingLineGroup group)
    {
        var count = 0;
        foreach (var line in Lines)
        {
            if (line.Group == group)
                count++;
        }

        return count;
    }
}

/// <summary>The https link an action names, kept per mail only when the sender passed its check.</summary>
public sealed record BriefingActionLink(string Url, string Site);

/// <summary>
/// A checked action of one processed mail as the mail flow returned it, with its verified https link when it has one.
/// <see cref="MailFlowActionMap.ButtonOf"/> turns it into a button: Pay, Track and Check in only with <see cref="Link"/>.
/// </summary>
public sealed record BriefingMailAction(MailFlowAction Action, Uri? Link, string Site);
