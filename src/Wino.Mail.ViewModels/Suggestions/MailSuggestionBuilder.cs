#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels.Helpers;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>What a page knows about the text besides the model's answer.</summary>
/// <param name="Today">Days before it offer nothing.</param>
/// <param name="ReferenceLocal">"Now" for the model: when the message was sent, or the current time for a draft.</param>
/// <param name="IsSentByUser">The message is the user's own, so a promise in it is theirs.</param>
/// <param name="HasInvitation">The message carries an invitation, whose card already shows the event.</param>
/// <param name="IsBulk">A newsletter or other list mail: its dates are offers, not requests, so only codes and flights are offered.</param>
/// <param name="CanCreateTask">The account of the message has a task list to hold a task.</param>
/// <param name="CanAddToCalendar">The account of the message has a calendar it can write to.</param>
/// <param name="ActsAfterSend">A draft: a task or an event is made once the message is sent, so the labels say so.</param>
public sealed record MailSuggestionContext(
    DateOnly Today,
    DateTime ReferenceLocal,
    bool IsSentByUser = false,
    bool HasInvitation = false,
    bool IsBulk = false,
    bool CanCreateTask = false,
    bool CanAddToCalendar = false,
    bool ActsAfterSend = false);

/// <summary>
/// Turns the local model's answer for a message or a draft into suggestion chips. A card needs details the model is
/// sure of; everything it is less sure of stays an underline with a menu.
/// </summary>
public static class MailSuggestionBuilder
{
    public const float MinimumConfidence = SuggestionConfidence.SureConfidence;

    /// <summary>A wrong code is worse than none.</summary>
    public const float MinimumCodeConfidence = 0.9f;

    /// <summary>More cards than this read as noise; the underlined dates keep their menus.</summary>
    public const int MaximumCards = 3;

    private sealed record Moment(MailDetectedDate Date, DateModifier Modifier, string SourceText);

    /// <summary>The cards for a message the user reads.</summary>
    public static List<MailSuggestionViewModel> BuildForReader(TextAnalysis analysis, MailSuggestionContext context)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(context);

        var cards = new List<MailSuggestionViewModel>(MaximumCards);
        var sure = analysis.Entities.Where(static entity => entity.Confidence >= MinimumConfidence).OrderBy(static entity => entity.Start).ToList();
        var moments = ReadMoments(sure, context);
        var place = sure.FirstOrDefault(static entity => entity.Kind == EntityKind.Location);
        var location = place is null ? null : string.IsNullOrWhiteSpace(place.Normalized) ? place.Text : place.Normalized;

        if (FindCode(analysis, CodeKind.Otp) is { } otp)
        {
            cards.Add(new MailSuggestionViewModel(
                MailSuggestionKind.VerificationCode,
                $"code|{otp}",
                WinoIconGlyph.Key,
                Translator.MailSuggestion_Kind_Code,
                otp,
                [new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_CopyCode, WinoIconGlyph.Copy)])
            {
                CopyText = otp
            });
        }

        if (FindCode(analysis, CodeKind.Flight) is { } flight && moments.Count > 0)
        {
            var moment = moments[0];
            moments.RemoveAt(0);
            var title = string.Format(CultureInfo.CurrentCulture, Translator.MailSuggestion_FlightFormat, flight);
            AddDated(cards, context, MailSuggestionKind.Flight, WinoIconGlyph.Airplane, Translator.MailSuggestion_Kind_Flight, moment,
                [MailSuggestionActionKind.AddToCalendar], titlePrefix: flight, itemTitle: title, location: null);
        }

        var isMeeting = analysis.Signals.Contains(TextSignal.MeetingRequest) && !context.HasInvitation;
        var isDue = analysis.Signals.Contains(TextSignal.Deadline) || (context.IsSentByUser && analysis.Signals.Contains(TextSignal.Commitment));
        var asksSomething = isMeeting || isDue || analysis.Signals.Contains(TextSignal.Question);
        var amount = sure.Select(static entity => entity.Value).OfType<AmountValue>().FirstOrDefault();

        if (!context.IsBulk)
        {
            foreach (var moment in moments)
            {
                if (cards.Count >= MaximumCards)
                    break;

                var isDueDay = moment.Modifier is DateModifier.By or DateModifier.Before or DateModifier.Until;
                var hasTime = moment.Date.Time is not null;

                if (isDueDay || (isDue && !(isMeeting && hasTime)))
                {
                    AddDated(cards, context, MailSuggestionKind.Deadline, WinoIconGlyph.TaskList, Translator.MailSuggestion_Kind_Deadline, moment,
                        [MailSuggestionActionKind.CreateTask, MailSuggestionActionKind.AddToCalendar], titlePrefix: null, itemTitle: null, location: null);
                }
                else if (isMeeting && (hasTime || location is not null))
                {
                    AddDated(cards, context, MailSuggestionKind.Meeting, WinoIconGlyph.CalendarAdd, Translator.MailSuggestion_Kind_Meeting, moment,
                        [MailSuggestionActionKind.AddToCalendar, MailSuggestionActionKind.CreateTask], titlePrefix: null, itemTitle: null, location);
                    location = null;
                }
                else if (amount is not null && moments.Count == 1 && !isMeeting)
                {
                    var money = FormatAmount(amount);
                    var title = string.Format(CultureInfo.CurrentCulture, Translator.MailSuggestion_PayFormat, money);
                    AddDated(cards, context, MailSuggestionKind.Payment, WinoIconGlyph.Payment, Translator.MailSuggestion_Kind_Payment, moment,
                        [MailSuggestionActionKind.CreateTask, MailSuggestionActionKind.AddToCalendar], titlePrefix: money, itemTitle: title, location: null);
                    amount = null;
                }
                else if (asksSomething && !context.IsSentByUser)
                {
                    // "Let me know in a week": a day with a request around it and nothing to attend.
                    AddDated(cards, context, MailSuggestionKind.FollowUp, WinoIconGlyph.Reminder, Translator.MailSuggestion_Kind_FollowUp, moment,
                        [MailSuggestionActionKind.CreateTask, MailSuggestionActionKind.AddToCalendar], titlePrefix: null, itemTitle: null, location: null);
                }
            }
        }

        if (cards.Count < MaximumCards && FindCode(analysis, CodeKind.Tracking) is { } tracking)
        {
            cards.Add(new MailSuggestionViewModel(
                MailSuggestionKind.TrackingNumber,
                $"tracking|{tracking}",
                WinoIconGlyph.Package,
                Translator.MailSuggestion_Kind_Tracking,
                tracking,
                [new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_Copy, WinoIconGlyph.Copy)])
            {
                CopyText = tracking
            });
        }

        if (cards.Count < MaximumCards && FindCode(analysis, CodeKind.Order) is { } order)
        {
            cards.Add(new MailSuggestionViewModel(
                MailSuggestionKind.OrderNumber,
                $"order|{order}",
                WinoIconGlyph.Package,
                Translator.MailSuggestion_Kind_Order,
                order,
                [new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_Copy, WinoIconGlyph.Copy)])
            {
                CopyText = order
            });
        }

        return cards;
    }

    /// <summary>
    /// The cards for the user's own text in a draft: a meeting they propose, a promise they make, an answer they ask
    /// for by a day (a reminder when no reply comes), and an attachment they mention without attaching one.
    /// </summary>
    public static List<MailSuggestionViewModel> BuildForComposer(TextAnalysis analysis, MailSuggestionContext context, bool hasAttachments)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(context);

        var cards = new List<MailSuggestionViewModel>(MaximumCards);
        var sure = analysis.Entities.Where(static entity => entity.Confidence >= MinimumConfidence).OrderBy(static entity => entity.Start).ToList();
        var moments = ReadMoments(sure, context);
        var place = sure.FirstOrDefault(static entity => entity.Kind == EntityKind.Location);
        var location = place is null ? null : string.IsNullOrWhiteSpace(place.Normalized) ? place.Text : place.Normalized;

        if (analysis.Signals.Contains(TextSignal.AttachmentMention) && !hasAttachments)
        {
            cards.Add(new MailSuggestionViewModel(
                MailSuggestionKind.MissingAttachment,
                "attachment",
                WinoIconGlyph.Attachment,
                Translator.MailSuggestion_Kind_Attachment,
                Translator.MailSuggestion_AttachmentTitle,
                [new MailSuggestionAction(MailSuggestionActionKind.AttachFiles, Translator.MailSuggestion_AttachFiles, WinoIconGlyph.Attachment)]));
        }

        var isMeeting = analysis.Signals.Contains(TextSignal.MeetingRequest);
        var isPromise = analysis.Signals.Contains(TextSignal.Commitment);
        var asksAnswer = analysis.Signals.Contains(TextSignal.Deadline) || analysis.Signals.Contains(TextSignal.Question);
        var promiseUsed = false;
        var replyUsed = false;

        foreach (var moment in moments)
        {
            if (cards.Count >= MaximumCards)
                break;

            var isDueDay = moment.Modifier is DateModifier.By or DateModifier.Before or DateModifier.Until;
            var hasTime = moment.Date.Time is not null;

            if (isMeeting && (hasTime || !isDueDay) && !(isPromise && isDueDay))
            {
                AddDated(cards, context, MailSuggestionKind.Meeting, WinoIconGlyph.CalendarAdd, Translator.MailSuggestion_Kind_Meeting, moment,
                    [MailSuggestionActionKind.AddToCalendar], titlePrefix: null, itemTitle: null, location);
                location = null;
                isMeeting = false;
            }
            else if (isPromise && !promiseUsed)
            {
                AddDated(cards, context, MailSuggestionKind.Commitment, WinoIconGlyph.TaskList, Translator.MailSuggestion_Kind_Commitment, moment,
                    [MailSuggestionActionKind.CreateTask], titlePrefix: null, itemTitle: null, location: null);
                promiseUsed = true;
            }
            else if (asksAnswer && !replyUsed)
            {
                var days = Math.Max(1, moment.Date.Date.DayNumber - context.Today.DayNumber);
                AddDated(cards, context, MailSuggestionKind.WaitingForReply, WinoIconGlyph.Reminder, Translator.MailSuggestion_Kind_WaitingForReply, moment,
                    [MailSuggestionActionKind.RemindIfNoReply], titlePrefix: null, itemTitle: null, location: null, followUpDays: days);
                replyUsed = true;
            }
        }

        return cards;
    }

    /// <summary>
    /// The cards for a draft read sentence by sentence, so each day gets the meaning of its own sentence. One reminder
    /// and one attachment card at most, since the draft has one of each.
    /// </summary>
    public static List<MailSuggestionViewModel> BuildForComposer(IReadOnlyList<TextAnalysis> sentences, MailSuggestionContext context, bool hasAttachments)
    {
        ArgumentNullException.ThrowIfNull(sentences);

        var cards = new List<MailSuggestionViewModel>(MaximumCards);

        foreach (var sentence in sentences)
        {
            foreach (var card in BuildForComposer(sentence, context, hasAttachments))
            {
                if (cards.Count >= MaximumCards)
                    return cards;

                if (cards.Exists(existing => existing.Key == card.Key))
                    continue;

                if (card.Kind is MailSuggestionKind.WaitingForReply or MailSuggestionKind.MissingAttachment &&
                    cards.Exists(existing => existing.Kind == card.Kind))
                    continue;

                cards.Add(card);
            }
        }

        return cards;
    }

    private static string? FindCode(TextAnalysis analysis, CodeKind kind)
        => analysis.Entities
            .Where(static entity => entity.Confidence >= MinimumCodeConfidence)
            .Select(static entity => entity.Value)
            .OfType<CodeValue>()
            .FirstOrDefault(value => value.Kind == kind && !string.IsNullOrWhiteSpace(value.Code))?.Code;

    /// <summary>
    /// Every upcoming day or range in the text, each with the time written next to it ("on Thursday at 3 PM" is one
    /// moment). A time written alone is no moment: it has no day to put on a calendar.
    /// </summary>
    private static List<Moment> ReadMoments(List<TextEntity> sure, MailSuggestionContext context)
    {
        var moments = new List<Moment>();

        for (var i = 0; i < sure.Count; i++)
        {
            var first = i;
            MailDetectedDate? date;
            var modifier = DateModifier.None;

            if (sure[i].Value is DateValue day)
            {
                // "on Tuesday, December 15" is read as two dates of the same day.
                while (i + 1 < sure.Count && sure[i + 1].Value is DateValue sameDay && sameDay.Date == day.Date &&
                       DetectedDateMapping.AreAdjacent(sure[i].End, sure[i + 1].Start))
                {
                    i++;
                    day = sameDay;
                }

                modifier = day.Modifier;
                EntityValue? time = null;

                if (i + 1 < sure.Count && DetectedDateMapping.CanPair(day, sure[i + 1].Value) && DetectedDateMapping.AreAdjacent(sure[i].End, sure[i + 1].Start))
                {
                    time = sure[i + 1].Value;
                    i++;
                }
                else if (first > 0 && DetectedDateMapping.CanPair(sure[first - 1].Value, day) && DetectedDateMapping.AreAdjacent(sure[first - 1].End, sure[first].Start))
                {
                    time = sure[first - 1].Value;
                    first--;
                }

                date = DetectedDateMapping.ToMailDate(first, sure[first].Text, day, sure[first].Confidence, time, context.ReferenceLocal);
            }
            else if (sure[i].Value is DateRangeValue { Relative: DateRangeRelative.None } range)
            {
                date = DetectedDateMapping.ToMailDate(i, sure[i].Text, range, sure[i].Confidence, null, context.ReferenceLocal);
            }
            else
            {
                continue;
            }

            if (date is null || date.EndDate < context.Today)
                continue;

            var source = string.Join(' ', sure.Skip(first).Take(i - first + 1).Select(static entity => entity.Text.Trim()));
            if (!moments.Exists(existing => existing.Date.Date == date.Date && existing.Date.Time == date.Time))
                moments.Add(new Moment(date, modifier, source));
        }

        return moments;
    }

    /// <summary>
    /// Adds a chip for a day with the actions the account can carry out. An account without a task list gets no
    /// Create task, one without a calendar no Add to calendar, and a chip left with nothing to do is not added.
    /// </summary>
    private static void AddDated(
        List<MailSuggestionViewModel> cards,
        MailSuggestionContext context,
        MailSuggestionKind kind,
        WinoIconGlyph glyph,
        string kindLabel,
        Moment moment,
        MailSuggestionActionKind[] actionKinds,
        string? titlePrefix,
        string? itemTitle,
        string? location,
        int followUpDays = 0)
    {
        var actions = new List<MailSuggestionAction>(actionKinds.Length);
        foreach (var actionKind in actionKinds)
        {
            if (actionKind == MailSuggestionActionKind.CreateTask && !context.CanCreateTask)
                continue;

            if (actionKind == MailSuggestionActionKind.AddToCalendar && !context.CanAddToCalendar)
                continue;

            actions.Add(CreateAction(actionKind, context.ActsAfterSend));
        }

        if (actions.Count == 0)
            return;

        var (start, end, isAllDay) = MailRenderingPageViewModel.GetEventTimes(moment.Date);
        var when = FormatMoment(moment.Date);

        // A task is due on a day; the calendar gets the time too.
        cards.Add(new MailSuggestionViewModel(
            kind,
            $"{kind}|{start:yyyyMMddHHmm}|{moment.SourceText}",
            glyph,
            kindLabel,
            string.IsNullOrWhiteSpace(titlePrefix) ? when : $"{titlePrefix} · {when}",
            actions)
        {
            Start = start,
            End = end,
            IsAllDay = isAllDay,
            Location = location,
            ItemTitle = itemTitle,
            FollowUpDays = followUpDays
        });
    }

    private static MailSuggestionAction CreateAction(MailSuggestionActionKind kind, bool afterSend) => kind switch
    {
        MailSuggestionActionKind.AddToCalendar => new MailSuggestionAction(kind, afterSend ? Translator.MailSuggestion_AddToCalendarAfterSend : Translator.Reader_Date_AddToCalendar, WinoIconGlyph.CalendarAdd),
        MailSuggestionActionKind.CreateTask => new MailSuggestionAction(kind, afterSend ? Translator.MailSuggestion_CreateTaskAfterSend : Translator.Reader_Date_CreateTask, WinoIconGlyph.TaskList),
        MailSuggestionActionKind.RemindIfNoReply => new MailSuggestionAction(kind, Translator.MailSuggestion_RemindIfNoReply, WinoIconGlyph.Reminder),
        MailSuggestionActionKind.AttachFiles => new MailSuggestionAction(kind, Translator.MailSuggestion_AttachFiles, WinoIconGlyph.Attachment),
        _ => new MailSuggestionAction(kind, Translator.MailSuggestion_Copy, WinoIconGlyph.Copy)
    };

    /// <summary>"Thu, December 17, 3:00 PM", "Thu, December 17" or "Tue, January 12 – Thu, January 14".</summary>
    public static string FormatMoment(MailDetectedDate date)
    {
        ArgumentNullException.ThrowIfNull(date);

        var culture = CultureInfo.CurrentCulture;
        var start = FormatDay(date.Date, culture);

        if (date.Time is not { } time)
            return date.EndDate == date.Date ? start : $"{start} – {FormatDay(date.EndDate, culture)}";

        var text = $"{start}, {time.ToString("t", culture)}";
        return date.EndTime is { } endTime ? $"{text} – {endTime.ToString("t", culture)}" : text;
    }

    private static string FormatDay(DateOnly day, CultureInfo culture)
    {
        var value = day.ToDateTime(TimeOnly.MinValue);
        return $"{value.ToString("ddd", culture)}, {value.ToString("M", culture)}";
    }

    private static string FormatAmount(AmountValue amount)
        => string.IsNullOrWhiteSpace(amount.Currency)
            ? amount.Amount.ToString("N2", CultureInfo.CurrentCulture)
            : $"{amount.Amount.ToString("N2", CultureInfo.CurrentCulture)} {amount.Currency}";
}
