#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Contracts.Flow;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// Builds the one list of suggestions the reader card shows: the actions Wino Intelligence stored for the mail first, then the verified device code,
/// then the on-device chips in their own order. A fact found twice is shown once and the first source wins, so Wino
/// Intelligence beats the device and a one-time code beats the same digits read as a tracking number. Facts are
/// compared by their typed value, never by their labels.
/// </summary>
public static class ReaderSuggestionMerger
{
    public static List<MailSuggestionViewModel> Merge(params IEnumerable<MailSuggestionViewModel>[] sourcesInOrder)
    {
        ArgumentNullException.ThrowIfNull(sourcesInOrder);

        var merged = new List<MailSuggestionViewModel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var source in sourcesInOrder)
        {
            foreach (var suggestion in source)
            {
                if (seen.Add(ValueKey(suggestion)))
                    merged.Add(suggestion);
            }
        }

        return merged;
    }

    /// <summary>The chip for a one-time code the device verified before the reader opened the message.</summary>
    public static MailSuggestionViewModel CreateCodeSuggestion(string code, MailSuggestionSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        return new MailSuggestionViewModel(
            MailSuggestionKind.VerificationCode,
            $"code|{code}",
            WinoIconGlyph.Key,
            Translator.MailSuggestion_Kind_Code,
            code,
            [new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_CopyCode, WinoIconGlyph.Copy)])
        {
            CopyText = code,
            Source = source
        };
    }

    /// <summary>
    /// The suggestions of the actions Wino Intelligence stored for the mail, in the order it returned them. Each action
    /// gets the button <see cref="MailFlowActionMap.ButtonOf"/> gives it, so the reader and the briefing card agree: Pay,
    /// Track and Check in only with a verified https link, and an action without a button is left out.
    /// </summary>
    public static List<MailSuggestionViewModel> FromMailFlow(IEnumerable<BriefingMailAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);

        var suggestions = new List<MailSuggestionViewModel>();
        foreach (var stored in actions)
        {
            if (FromMailFlow(stored) is { } suggestion)
                suggestions.Add(suggestion);
        }

        return suggestions;
    }

    private static MailSuggestionViewModel? FromMailFlow(BriefingMailAction stored)
    {
        var action = stored.Action;
        var link = stored.Link;
        var key = $"flow|{action.Id}";

        switch (MailFlowActionMap.ButtonOf(action.Type, link is not null))
        {
            case BriefingLineActionKind.CopyCode when action is MailFlowOneTimeCode { Code: { Length: > 0 } code }:
                return CreateCodeSuggestion(code.Trim(), MailSuggestionSource.WinoIntelligence);

            case BriefingLineActionKind.AddToCalendar when action is MailFlowCalendarEvent calendarEvent:
            {
                var isAllDay = calendarEvent.End is null && calendarEvent.Start.TimeOfDay == TimeSpan.Zero;
                var end = calendarEvent.End ?? (isAllDay ? calendarEvent.Start.AddDays(1) : calendarEvent.Start.AddHours(1));
                return new MailSuggestionViewModel(
                    MailSuggestionKind.Meeting,
                    key,
                    WinoIconGlyph.CalendarAdd,
                    Translator.MailSuggestion_Kind_Event,
                    FormatWhen(calendarEvent.Start, calendarEvent.End, isAllDay),
                    [new MailSuggestionAction(MailSuggestionActionKind.AddToCalendar, Translator.Reader_Date_AddToCalendar, WinoIconGlyph.CalendarAdd)])
                {
                    Start = calendarEvent.Start,
                    End = end,
                    IsAllDay = isAllDay,
                    ItemTitle = string.IsNullOrWhiteSpace(calendarEvent.Title) ? null : calendarEvent.Title,
                    Location = string.IsNullOrWhiteSpace(calendarEvent.Location) ? null : calendarEvent.Location,
                    Source = MailSuggestionSource.WinoIntelligence
                };
            }

            case BriefingLineActionKind.Reply when action is MailFlowReplyExpected reply:
                return new MailSuggestionViewModel(
                    MailSuggestionKind.ReplyExpected,
                    key,
                    WinoIconGlyph.Reply,
                    Translator.MailSuggestion_Kind_Reply,
                    reply.DueDate is { } due ? FormatDay(due) : reply.Text?.Trim() ?? string.Empty,
                    [new MailSuggestionAction(MailSuggestionActionKind.Reply, Translator.DailyBriefing_ActionReply, WinoIconGlyph.Reply)])
                {
                    Source = MailSuggestionSource.WinoIntelligence
                };

            case BriefingLineActionKind.Pay when action is MailFlowPaymentDue payment && link is not null:
            {
                var amount = payment.Amount is { } value
                    ? $"{value.ToString("N2", CultureInfo.CurrentCulture)} {payment.Currency}".Trim()
                    : string.Empty;
                var title = amount.Length > 0 ? amount : payment.DueDate is { } dueDate ? FormatDay(dueDate) : stored.Site;
                return new MailSuggestionViewModel(
                    MailSuggestionKind.Payment,
                    key,
                    WinoIconGlyph.Payment,
                    Translator.MailSuggestion_Kind_Payment,
                    title,
                    [new MailSuggestionAction(MailSuggestionActionKind.OpenLink, Translator.BriefingOpenItems_ActionPay, WinoIconGlyph.Payment)])
                {
                    LinkAddress = link,
                    PrimaryActionText = amount.Length > 0
                        ? string.Format(CultureInfo.CurrentCulture, Translator.MailSuggestion_PayValueFormat, amount)
                        : null,
                    Source = MailSuggestionSource.WinoIntelligence
                };
            }

            case BriefingLineActionKind.Track when action is MailFlowShipment shipment && link is not null:
            {
                var number = shipment.TrackingNumber?.Trim() ?? string.Empty;
                var actions = new List<MailSuggestionAction>(2)
                {
                    new(MailSuggestionActionKind.OpenLink, Translator.DailyBriefing_ActionTrackShipment, WinoIconGlyph.Package)
                };
                if (number.Length > 0)
                    actions.Add(new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_CopyTrackingNumber, WinoIconGlyph.Copy));

                return new MailSuggestionViewModel(
                    MailSuggestionKind.TrackingNumber,
                    key,
                    WinoIconGlyph.Package,
                    Translator.MailSuggestion_Kind_Tracking,
                    number.Length > 0 ? number : stored.Site,
                    actions)
                {
                    LinkAddress = link,
                    CopyText = number.Length > 0 ? number : null,
                    Source = MailSuggestionSource.WinoIntelligence
                };
            }

            case BriefingLineActionKind.CheckIn when action is MailFlowBooking booking && link is not null:
            {
                var reference = booking.Reference?.Trim() ?? string.Empty;
                var actions = new List<MailSuggestionAction>(2)
                {
                    new(MailSuggestionActionKind.OpenLink, Translator.DailyBriefing_ActionCheckIn, WinoIconGlyph.Airplane)
                };
                if (reference.Length > 0)
                    actions.Add(new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_CopyReference, WinoIconGlyph.Copy));

                var title = reference.Length > 0
                    ? reference
                    : booking.Start is { } start ? FormatWhen(start, booking.End, start.TimeOfDay == TimeSpan.Zero) : stored.Site;
                return new MailSuggestionViewModel(
                    MailSuggestionKind.Booking,
                    key,
                    WinoIconGlyph.Airplane,
                    Translator.MailSuggestion_Kind_Booking,
                    title,
                    actions)
                {
                    LinkAddress = link,
                    CopyText = reference.Length > 0 ? reference : null,
                    Source = MailSuggestionSource.WinoIntelligence
                };
            }

            default:
                return null;
        }
    }

    /// <summary>"Thu, January 7, 3:00 PM", with the end time when it is on the same day; the day alone for an all-day event.</summary>
    private static string FormatWhen(DateTime start, DateTime? end, bool isAllDay)
    {
        var culture = CultureInfo.CurrentCulture;
        var day = FormatDay(DateOnly.FromDateTime(start));
        if (isAllDay)
            return day;

        var text = $"{day}, {start.ToString("t", culture)}";
        return end is { } finish && finish.Date == start.Date && finish > start ? $"{text} – {finish.ToString("t", culture)}" : text;
    }

    private static string FormatDay(DateOnly day)
    {
        var culture = CultureInfo.CurrentCulture;
        var value = day.ToDateTime(TimeOnly.MinValue);
        return $"{value.ToString("ddd", culture)}, {value.ToString("M", culture)}";
    }

    /// <summary>
    /// A value two suggestions share when they are the same fact, so the card shows one button per fact. The fact is the
    /// typed action, not the label: a code once whatever it was read as, one reply per mail ("Reply" from Wino Intelligence
    /// and a device "Follow up" are the same request), one event per start time and one due date per day.
    /// </summary>
    public static string ValueKey(MailSuggestionViewModel suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);

        if (!string.IsNullOrWhiteSpace(suggestion.CopyText))
            return $"copy|{NormalizeCode(suggestion.CopyText)}";

        if (suggestion.Kind is MailSuggestionKind.ReplyExpected or MailSuggestionKind.FollowUp)
            return "reply";

        if (suggestion.Start != default)
        {
            return suggestion.Kind is MailSuggestionKind.Meeting or MailSuggestionKind.Flight or MailSuggestionKind.Booking
                ? $"event|{suggestion.Start.Ticks}|{suggestion.IsAllDay}"
                : $"due|{DateOnly.FromDateTime(suggestion.Start).DayNumber}";
        }

        return $"key|{suggestion.Key}";
    }

    public static string NormalizeCode(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsWhiteSpace(character) || character is '-' or '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014')
                continue;

            builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }
}
