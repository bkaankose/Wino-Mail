#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Helpers;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>
/// The quick event popup reads a date, a time or time range, a duration and a location out of the title, and a time
/// out of text typed into the start or end box. The page shows both as suggestions. What they fill sits on top of the
/// selection the popup opened with; a value the user changed by hand is never overwritten.
/// </summary>
public partial class CalendarPageViewModel
{
    private static readonly EntityKind[] QuickEventTimeKinds =
        [EntityKind.Date, EntityKind.DateRange, EntityKind.Time, EntityKind.TimeRange, EntityKind.Duration];

    private QuickEventBaseline? _quickEventBaseline;
    private bool _isApplyingQuickEventDetails;
    private bool _quickEventTimesEdited;
    private bool _quickEventLocationEdited;
    private bool _quickEventDayFilled;
    private bool _isQuickEventTimeTextForStart;

    /// <summary>Wino's local models for the quick event popup; null where the head composes none.</summary>
    public ILocalAiService? LocalAi { get; }

    /// <summary>What the title says about the event's day, time and place.</summary>
    public SmartSuggestionSource QuickEventSuggestions { get; }

    /// <summary>What text typed into the start or end time box means ("8pm", "2 to 4", "1 hour").</summary>
    public SmartSuggestionSource QuickEventTimeSuggestions { get; }

    partial void OnEventNameChanged(string value) => QuickEventSuggestions.TextChanged(value);

    partial void OnLocationChanged(string value)
    {
        if (_quickEventBaseline is null || _isApplyingQuickEventDetails || _quickEventLocationEdited)
            return;

        _quickEventLocationEdited = true;
        QuickEventSuggestions.ValueChanged();
    }

    /// <summary>
    /// Text submitted in the start or end time box. A time the box knows is handled as before (false); anything else
    /// goes to the local model, and what it finds is suggested for the event's times (true).
    /// </summary>
    public bool SubmitQuickEventTimeText(string text, bool isStart)
    {
        if (!string.IsNullOrWhiteSpace(text) && CurrentSettings?.GetTimeSpan(text) is TimeSpan typed)
            return SubmitQuickEventClockTime(typed, isStart);

        if (string.IsNullOrWhiteSpace(text) || CurrentSettings is null ||
            LocalAi is not { } localAi || !QuickEventTimeSuggestions.IsActive)
        {
            return false;
        }

        _ = OfferQuickEventTimeAsync(localAi, text, isStart);
        return true;
    }

    /// <summary>
    /// A clock time typed in a time box ("8pm", "20:00") is shown in the box's own format. A new start keeps the event's
    /// length, so typing a start later than the end does not leave an event that cannot be saved.
    /// </summary>
    private bool SubmitQuickEventClockTime(TimeSpan typed, bool isStart)
    {
        if (CurrentSettings is not { } settings || IsAllDay)
            return false;

        if (!isStart)
        {
            SelectedEndTimeString = settings.GetTimeString(typed);
            return true;
        }

        var length = QuickEventDefaultDuration;
        if (settings.GetTimeSpan(SelectedStartTimeString) is TimeSpan currentStart &&
            settings.GetTimeSpan(SelectedEndTimeString) is TimeSpan currentEnd &&
            currentEnd > currentStart)
        {
            length = currentEnd - currentStart;
        }

        var end = typed + length;
        SelectQuickEventTimeRange(typed, end.Days > 0 ? new TimeSpan(23, 59, 0) : end);
        return true;
    }

    private async Task OfferQuickEventTimeAsync(ILocalAiService localAi, string text, bool isStart)
    {
        var analysis = await localAi.AnalyzeAsync(text, AnalyzerProfile.QuickAdd);

        _isQuickEventTimeTextForStart = isStart;
        await QuickEventTimeSuggestions.OfferAsync(text, analysis);

        // Nothing was recognized: the box drops the text the way it drops any text that is not a time.
        if (QuickEventTimeSuggestions.State == SmartSuggestionState.None && _quickEventBaseline is not null)
        {
            if (isStart)
                SelectedStartTimeString = text;
            else
                SelectedEndTimeString = text;
        }
    }

    private ValueTask<SmartSuggestionProposal?> ProposeQuickEventAsync(string text, TextAnalysis analysis)
    {
        if (_quickEventBaseline is null || LocalAi is null || analysis.Entities.Count == 0)
            return ValueTask.FromResult<SmartSuggestionProposal?>(null);

        var context = LocalAi.CreateContext();
        var whenEntities = new List<TextEntity>(3);
        var when = new List<string>(3);
        var items = new List<SuggestionItem>(3);
        var settings = CurrentSettings;
        var dateEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DateValue or DateRangeValue);
        var hasDate = dateEntity is not null;

        void UseTime(TextEntity? entity)
        {
            if (entity is null)
                return;

            whenEntities.Add(entity);
            when.Add(entity.Value switch
            {
                TimeValue { Time: not null } timeValue when settings is not null
                    => settings.GetTimeString(SmartTextDetails.ResolveTime(timeValue, hasDate, context.ReferenceLocal).ToTimeSpan()),
                TimeRangeValue rangeValue when settings is not null
                    => FormatRange(settings, SmartTextDetails.ResolveTimeRange(rangeValue, context.ReferenceLocal)),
                _ => SmartTextDetails.FormatChip(entity, context) ?? entity.Text
            });
        }

        UseTime(dateEntity);

        if (!_quickEventTimesEdited)
        {
            var timeRange = analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeRangeValue);
            UseTime(timeRange ?? analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeValue { Time: not null }));

            if (timeRange is null)
                UseTime(analysis.Entities.FirstOrDefault(static entity => entity.Value is DurationValue));
        }

        if (whenEntities.Count > 0)
        {
            var source = SmartTextDetails.SourceOf(text, whenEntities);
            items.Add(new SuggestionItem(
                SuggestionField.When,
                Translator.SmartSuggestion_When,
                string.Join(", ", when),
                source,
                whenEntities.Min(static entity => entity.Confidence),
                SuggestionMuteStore.CreateKey(AnalyzerProfile.QuickAdd, SuggestionField.When, source)));
        }

        if (!_quickEventLocationEdited && analysis.Entities.FirstOrDefault(static entity => entity.Kind == EntityKind.Location) is { } place)
        {
            items.Add(new SuggestionItem(
                SuggestionField.Location,
                Translator.QuickEventDialog_Location,
                place.Normalized ?? place.Text,
                place.Text,
                place.Confidence,
                SuggestionMuteStore.CreateKey(AnalyzerProfile.QuickAdd, SuggestionField.Location, place.Text)));
        }

        if (items.Count == 0)
            return ValueTask.FromResult<SmartSuggestionProposal?>(null);

        var title = SmartTextDetails.ResolveTitle(text, analysis, items.Exists(static item => item.Field == SuggestionField.Location));
        if (!string.Equals(title, text.Trim(), StringComparison.Ordinal))
            items.Add(new SuggestionItem(SuggestionField.Title, Translator.SmartSuggestion_Title, title, string.Empty, 1f, string.Empty));

        return ValueTask.FromResult<SmartSuggestionProposal?>(SmartSuggestionProposal.Create(
            items,
            fields =>
            {
                FillQuickEvent(analysis, fields);
                return () => FillQuickEvent(TextAnalysis.Empty, fields);
            }));
    }

    private ValueTask<SmartSuggestionProposal?> ProposeQuickEventTimeAsync(string text, TextAnalysis analysis)
    {
        if (_quickEventBaseline is null || SelectedQuickEventDate is null || CurrentSettings is not { } settings ||
            settings.GetTimeSpan(SelectedStartTimeString) is not TimeSpan currentStartTime)
        {
            return ValueTask.FromResult<SmartSuggestionProposal?>(null);
        }

        var date = SmartTextDetails.First<DateValue>(analysis)?.Date;
        var timeRange = SmartTextDetails.First<TimeRangeValue>(analysis);
        var time = ReadQuickEventTime(analysis, date is not null);
        var duration = SmartTextDetails.First<DurationValue>(analysis)?.Duration;

        var currentStart = SelectedQuickEventDate.Value.Date.Add(currentStartTime);
        var currentEnd = QuickEventSelectionEnd ?? currentStart;
        var length = !IsAllDay && currentEnd > currentStart ? currentEnd - currentStart : QuickEventDefaultDuration;
        var day = date?.ToDateTime(TimeOnly.MinValue) ?? currentStart.Date;

        DateTime start;
        DateTime end;

        if (timeRange is not null)
        {
            var (rangeStart, rangeEnd) = SmartTextDetails.ResolveTimeRange(timeRange, DateTime.Now);
            start = day.Add(rangeStart.ToTimeSpan());
            end = day.Add(rangeEnd.ToTimeSpan());
        }
        else if (time is TimeOnly typedTime && _isQuickEventTimeTextForStart)
        {
            start = day.Add(typedTime.ToTimeSpan());
            end = start.Add(duration is { } typedLength && typedLength > TimeSpan.Zero ? typedLength : length);
        }
        else if (time is TimeOnly typedEnd)
        {
            start = day.Add(currentStartTime);
            end = day.Add(typedEnd.ToTimeSpan());
        }
        else if (duration is { } typedDuration && typedDuration > TimeSpan.Zero)
        {
            start = day.Add(currentStartTime);
            end = start.Add(typedDuration);
        }
        else if (date is not null)
        {
            start = day.Add(currentStartTime);
            end = start.Add(length);
        }
        else
        {
            return ValueTask.FromResult<SmartSuggestionProposal?>(null);
        }

        if (end <= start)
            end = end.AddDays(1);

        var times = $"{settings.GetTimeString(start.TimeOfDay)} – {settings.GetTimeString(end.TimeOfDay)}";
        var trimmed = text.Trim();
        var whenItem = new SuggestionItem(
            SuggestionField.When,
            Translator.SmartSuggestion_When,
            date is null ? times : $"{start.ToString("M", CultureInfo.CurrentCulture)}, {times}",
            trimmed,
            SmartTextDetails.Confidence(analysis, QuickEventTimeKinds),
            SuggestionMuteStore.CreateKey(AnalyzerProfile.QuickAdd, SuggestionField.When, trimmed));

        return ValueTask.FromResult<SmartSuggestionProposal?>(SmartSuggestionProposal.Create(
            [whenItem],
            _ =>
            {
                var previousStart = SelectedQuickEventDate;
                var previousEndDate = SelectedQuickEventEndDate;
                var wasAllDay = IsAllDay;
                var previousStartTime = SelectedStartTimeString;
                var previousEndTime = SelectedEndTimeString;

                SelectedQuickEventDate = start;
                SelectQuickEventTimeRange(start.TimeOfDay, end.TimeOfDay);
                SelectedQuickEventEndDate = end.Date;

                return () =>
                {
                    if (_quickEventBaseline is null)
                        return;

                    SelectedQuickEventDate = previousStart;
                    SelectedStartTimeString = previousStartTime;
                    SelectedEndTimeString = previousEndTime;
                    IsAllDay = wasAllDay;
                    SelectedQuickEventEndDate = previousEndDate;
                };
            }));
    }

    /// <summary>
    /// Fills the accepted <paramref name="fields"/> the user has not changed from <paramref name="analysis"/>; a field that
    /// is not accepted, or an empty analysis, gets the selection the popup opened with back.
    /// </summary>
    private void FillQuickEvent(TextAnalysis analysis, IReadOnlySet<SuggestionField> fields)
    {
        if (_quickEventBaseline is not { } baseline || SelectedQuickEventDate is null || CurrentSettings is null)
            return;

        var usesWhen = fields.Contains(SuggestionField.When);
        var date = usesWhen ? SmartTextDetails.First<DateValue>(analysis)?.Date ?? SmartTextDetails.First<DateRangeValue>(analysis)?.Start : null;
        var timeRange = usesWhen ? SmartTextDetails.First<TimeRangeValue>(analysis) : null;
        var time = usesWhen ? ReadQuickEventTime(analysis, date is not null) : null;
        var duration = usesWhen ? SmartTextDetails.First<DurationValue>(analysis)?.Duration : null;
        var location = fields.Contains(SuggestionField.Location)
            ? analysis.Entities.FirstOrDefault(entity => entity.Kind == EntityKind.Location) is { } placeEntity ? placeEntity.Normalized ?? placeEntity.Text : null
            : null;

        _isApplyingQuickEventDetails = true;
        try
        {
            var day = date?.ToDateTime(TimeOnly.MinValue) ?? baseline.Start.Date;

            if (!_quickEventTimesEdited)
                ApplyQuickEventTimes(baseline, day, timeRange, time, duration);
            else if ((date is not null || _quickEventDayFilled) && SelectedQuickEventDate is DateTime current && current.Date != day)
                MoveQuickEventToDay(current, day);

            _quickEventDayFilled = date is not null;

            if (!_quickEventLocationEdited)
                Location = location ?? baseline.Location;
        }
        finally
        {
            _isApplyingQuickEventDetails = false;
        }
    }

    private static string FormatRange(Wino.Core.Domain.Models.Calendar.CalendarSettings settings, (TimeOnly Start, TimeOnly End) range)
        => $"{settings.GetTimeString(range.Start.ToTimeSpan())} – {settings.GetTimeString(range.End.ToTimeSpan())}";

    /// <summary>A bare hour is read the shared way (<see cref="SmartTextDetails.ResolveTime"/>): "lunch at 1" is 13:00.</summary>
    private static TimeOnly? ReadQuickEventTime(TextAnalysis analysis, bool hasDate)
    {
        var value = analysis.Entities.Select(static entity => entity.Value).OfType<TimeValue>().FirstOrDefault(static value => value.Time.HasValue);
        return value is null ? null : SmartTextDetails.ResolveTime(value, hasDate, DateTime.Now);
    }

    private void ApplyQuickEventTimes(QuickEventBaseline baseline, DateTime day, TimeRangeValue? timeRange, TimeOnly? time, TimeSpan? duration)
    {
        var range = timeRange is null ? ((TimeOnly Start, TimeOnly End)?)null : SmartTextDetails.ResolveTimeRange(timeRange, DateTime.Now);
        TimeSpan? start = range?.Start.ToTimeSpan() ?? time?.ToTimeSpan();
        TimeSpan? length = null;

        if (range is { } resolvedRange)
        {
            length = resolvedRange.End.ToTimeSpan() - resolvedRange.Start.ToTimeSpan();
            if (length <= TimeSpan.Zero)
                length += TimeSpan.FromDays(1);
        }
        else if (start is not null)
        {
            length = duration ?? (baseline.IsAllDay ? QuickEventDefaultDuration : baseline.Length);
        }
        else if (duration is not null && !baseline.IsAllDay)
        {
            start = baseline.Start.TimeOfDay;
            length = duration;
        }

        if (start is TimeSpan startTime && length is TimeSpan eventLength && eventLength > TimeSpan.Zero)
        {
            var startDate = day.Add(startTime);
            var endDate = startDate.Add(eventLength);
            SelectedQuickEventDate = startDate;
            SelectQuickEventTimeRange(startTime, endDate.TimeOfDay);
            SelectedQuickEventEndDate = endDate.Date;
            return;
        }

        // Nothing about the time was recognized: the selection the popup opened with, on the recognized day.
        SelectedQuickEventDate = day.Add(baseline.Start.TimeOfDay);
        if (baseline.IsAllDay)
        {
            IsAllDay = true;
        }
        else
        {
            IsAllDay = false;
            SelectedStartTimeString = baseline.StartTimeString;
            SelectedEndTimeString = baseline.EndTimeString;
        }

        SelectedQuickEventEndDate = baseline.EndDate is DateTime endDay ? day.Add(endDay.Date - baseline.Start.Date) : null;
    }

    private void MoveQuickEventToDay(DateTime current, DateTime day)
    {
        var shift = day - current.Date;
        SelectedQuickEventDate = current.Add(shift);
        if (SelectedQuickEventEndDate is DateTime endDate)
            SelectedQuickEventEndDate = endDate.Add(shift);
    }

    private void NoteQuickEventTimesEdited()
    {
        if (_quickEventBaseline is null || _isApplyingQuickEventDetails || _quickEventTimesEdited)
            return;

        _quickEventTimesEdited = true;
        QuickEventSuggestions.ValueChanged();
    }

    private void CaptureQuickEventBaseline()
    {
        if (SelectedQuickEventDate is not DateTime start)
            return;

        var length = !IsAllDay && QuickEventSelectionEnd is DateTime end && end > start ? end - start : QuickEventDefaultDuration;
        _quickEventBaseline = new QuickEventBaseline(start, SelectedQuickEventEndDate, IsAllDay, SelectedStartTimeString, SelectedEndTimeString, length, Location ?? string.Empty);
        _quickEventTimesEdited = false;
        _quickEventLocationEdited = false;
        _quickEventDayFilled = false;

        QuickEventSuggestions.Rebase();
    }

    private void ForgetQuickEventDetails()
    {
        _quickEventBaseline = null;
        _quickEventTimesEdited = false;
        _quickEventLocationEdited = false;
        QuickEventTimeSuggestions.Reset();
    }

    /// <summary>
    /// The title without the recognized date, time, duration and place, while the shortened title is accepted. The words
    /// leave the title only here, when the event is saved, never while the user types.
    /// </summary>
    private string GetQuickEventTitle()
    {
        var title = EventName ?? string.Empty;
        if (QuickEventSuggestions is { IsApplied: true, Analysis: { } analysis } &&
            QuickEventSuggestions.AppliedFields.Contains(SuggestionField.Title) &&
            string.Equals(QuickEventSuggestions.AnalyzedText, title, StringComparison.Ordinal))
        {
            return SmartTextDetails.ResolveTitle(title, analysis, QuickEventSuggestions.AppliedFields.Contains(SuggestionField.Location));
        }

        return title;
    }

    private sealed record QuickEventBaseline(
        DateTime Start,
        DateTime? EndDate,
        bool IsAllDay,
        string StartTimeString,
        string EndTimeString,
        TimeSpan Length,
        string Location);
}
