#nullable enable
using Wino.Mail.Contracts.Flow;

namespace Wino.Core.Domain.Models.Intelligence;

/// <summary>
/// The one place that maps a mail flow action type to its briefing category and its button. Nothing else picks a
/// category or a button: no keywords, labels or dates.
/// </summary>
public static class MailFlowActionMap
{
    /// <summary>The category of an item opened from <paramref name="type"/>; null for a one-time code, which is the code card and never an item.</summary>
    public static BriefingLineGroup? GroupOf(MailFlowActionType type) => type switch
    {
        MailFlowActionType.ReplyExpected or MailFlowActionType.PaymentDue or MailFlowActionType.Task => BriefingLineGroup.ToDo,
        MailFlowActionType.WaitingForAnswer => BriefingLineGroup.Waiting,
        MailFlowActionType.Shipment or MailFlowActionType.Booking or MailFlowActionType.Order
            or MailFlowActionType.CalendarEvent or MailFlowActionType.SecurityNotice => BriefingLineGroup.GoodToKnow,
        _ => null,
    };

    /// <summary>
    /// The button of an action of <paramref name="type"/>. <paramref name="hasLink"/>: the action carries a link the
    /// app sent, resolved to a verified https address. Pay, Track and Check in need that link; without it they have no
    /// button. The other types have no button either: the card opens the mail.
    /// </summary>
    public static BriefingLineActionKind ButtonOf(MailFlowActionType type, bool hasLink) => type switch
    {
        MailFlowActionType.ReplyExpected => BriefingLineActionKind.Reply,
        MailFlowActionType.PaymentDue when hasLink => BriefingLineActionKind.Pay,
        MailFlowActionType.Shipment when hasLink => BriefingLineActionKind.Track,
        MailFlowActionType.Booking when hasLink => BriefingLineActionKind.CheckIn,
        MailFlowActionType.OneTimeCode => BriefingLineActionKind.CopyCode,
        MailFlowActionType.CalendarEvent => BriefingLineActionKind.AddToCalendar,
        _ => BriefingLineActionKind.None,
    };

    /// <summary>The buttons that open the action's link.</summary>
    public static bool OpensLink(BriefingLineActionKind kind)
        => kind is BriefingLineActionKind.Pay or BriefingLineActionKind.Track or BriefingLineActionKind.CheckIn;
}
