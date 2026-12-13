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
using Wino.Services.LocalAi;

namespace Wino.Mail.ViewModels.Suggestions;

public enum ReaderSuggestionKind
{
    AddToCalendar,
    CreateTask,
    CopyCode
}

/// <summary>One action the reader offers for what the local model found in the shown message.</summary>
public sealed record ReaderSuggestion(
    ReaderSuggestionKind Kind,
    string Label,
    WinoIconGlyph Glyph,
    DateTime Start = default,
    DateTime End = default,
    bool IsAllDay = false,
    string? Code = null);

public static class ReaderSuggestionBuilder
{
    /// <summary>A reader action creates something, so it takes only details the model is sure of.</summary>
    public const float MinimumConfidence = SuggestionConfidence.SureConfidence;

    /// <summary>A wrong code is worse than none.</summary>
    public const float MinimumCodeConfidence = LocalMailAction.MinimumCodeConfidence;

    /// <summary>
    /// The actions for a message: a meeting request with a day becomes Add to calendar, a deadline (or a promise in a
    /// message the user sent) becomes a task due that day, a one-time code becomes Copy code. Days before
    /// <paramref name="today"/> offer nothing, and an invitation keeps its own card. <paramref name="referenceLocal"/> is
    /// "now" for the model (when the message was sent); a bare hour is read against it.
    /// </summary>
    public static List<ReaderSuggestion> Build(TextAnalysis analysis, DateOnly today, bool isSentByUser, bool hasInvitation, DateTime referenceLocal)
    {
        ArgumentNullException.ThrowIfNull(analysis);

        var suggestions = new List<ReaderSuggestion>(3);
        var culture = CultureInfo.CurrentCulture;
        var sure = analysis.Entities.Where(static entity => entity.Confidence >= MinimumConfidence).OrderBy(static entity => entity.Start).ToList();
        var dates = sure.Select(static entity => entity.Value).OfType<DateValue>().Where(value => value.Date >= today).ToList();

        if (!hasInvitation && analysis.Signals.Contains(TextSignal.MeetingRequest) && FindMeeting(sure, today, referenceLocal) is { } meeting)
        {
            var (start, end, isAllDay) = MailRenderingPageViewModel.GetEventTimes(meeting);

            suggestions.Add(new ReaderSuggestion(
                ReaderSuggestionKind.AddToCalendar,
                string.Format(culture, Translator.ReaderSuggestion_AddToCalendarFormat, FormatDay(start, isAllDay, culture)),
                WinoIconGlyph.CalendarAdd,
                start,
                end,
                isAllDay));
        }

        var hasDueSignal = analysis.Signals.Contains(TextSignal.Deadline) || (isSentByUser && analysis.Signals.Contains(TextSignal.Commitment));
        var dueDay = dates.FirstOrDefault(static value => value.Modifier is DateModifier.By or DateModifier.Before or DateModifier.Until) ?? dates.FirstOrDefault();

        if (hasDueSignal && dueDay is not null)
        {
            var due = dueDay.Date.ToDateTime(TimeOnly.MinValue);

            suggestions.Add(new ReaderSuggestion(
                ReaderSuggestionKind.CreateTask,
                string.Format(culture, Translator.ReaderSuggestion_CreateTaskFormat, FormatDay(due, isAllDay: true, culture)),
                WinoIconGlyph.TaskList,
                due,
                due,
                IsAllDay: true));
        }

        var code = analysis.Entities
            .Where(static entity => entity.Confidence >= MinimumCodeConfidence)
            .Select(static entity => entity.Value)
            .OfType<CodeValue>()
            .FirstOrDefault(static value => value.Kind == CodeKind.Otp && !string.IsNullOrWhiteSpace(value.Code));

        if (code is not null)
        {
            suggestions.Add(new ReaderSuggestion(
                ReaderSuggestionKind.CopyCode,
                string.Format(culture, Translator.ReaderSuggestion_CopyCodeFormat, code.Code),
                WinoIconGlyph.Copy,
                Code: code.Code));
        }

        return suggestions;
    }

    /// <summary>
    /// The first upcoming day with the time written next to it. When the text names one day and one time apart
    /// ("Friday works. Let's start at 3"), they are read together.
    /// </summary>
    private static MailDetectedDate? FindMeeting(List<TextEntity> sure, DateOnly today, DateTime referenceLocal)
    {
        for (var i = 0; i < sure.Count; i++)
        {
            if (sure[i].Value is not DateValue day || day.Date < today)
                continue;

            // "on Tuesday, December 15 at 3 PM" is read as two dates of the same day; the time sits next to the last one.
            while (i + 1 < sure.Count && sure[i + 1].Value is DateValue sameDay && sameDay.Date == day.Date &&
                   DetectedDateMapping.AreAdjacent(sure[i].End, sure[i + 1].Start))
            {
                i++;
                day = sameDay;
            }

            EntityValue? time = null;
            if (i + 1 < sure.Count && DetectedDateMapping.CanPair(day, sure[i + 1].Value) && DetectedDateMapping.AreAdjacent(sure[i].End, sure[i + 1].Start))
                time = sure[i + 1].Value;
            else if (i > 0 && DetectedDateMapping.CanPair(sure[i - 1].Value, day) && DetectedDateMapping.AreAdjacent(sure[i - 1].End, sure[i].Start))
                time = sure[i - 1].Value;
            else if (sure.Count(static entity => entity.Value is DateValue) == 1)
                time = sure.Select(static entity => entity.Value).FirstOrDefault(value => DetectedDateMapping.CanPair(day, value));

            return DetectedDateMapping.ToMailDate(i, sure[i].Text, day, sure[i].Confidence, time, referenceLocal);
        }

        return null;
    }

    private static string FormatDay(DateTime value, bool isAllDay, CultureInfo culture)
    {
        var day = $"{value.ToString("ddd", culture)}, {value.ToString("M", culture)}";

        return isAllDay ? day : $"{day}, {value.ToString("t", culture)}";
    }
}
