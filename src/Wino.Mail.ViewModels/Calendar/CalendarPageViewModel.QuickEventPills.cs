#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Mail.ViewModels.Helpers;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>
/// The day, time and place the local model reads in the quick event title, as pills above it. Turning a pill on fills
/// its fields at once; turning it off puts back what they held. The pill's words leave the title only when the event
/// is saved or opened in the full editor.
/// </summary>
public partial class CalendarPageViewModel
{
    private readonly ILocalAiService? _localAi;
    private SuggestionPillSet? _quickEventPills;
    private readonly Dictionary<SuggestionPillViewModel, Action> _quickEventRestore = [];

    public SuggestionPillSet QuickEventPills
        => _quickEventPills ??= new SuggestionPillSet(_localAi, BuildQuickEventPillsAsync, ExecuteUIThread, OnQuickEventPillChanged);

    partial void OnEventNameChanged(string value) => QuickEventPills.TextChanged(value);

    private ValueTask<IReadOnlyList<SuggestionItem>?> BuildQuickEventPillsAsync(string text, TextAnalysis analysis)
    {
        if (_localAi is null || CurrentSettings is not { } settings)
            return ValueTask.FromResult<IReadOnlyList<SuggestionItem>?>(null);

        var context = _localAi.CreateContext();
        var items = new List<SuggestionItem>(2);

        if (ReadQuickEventWhen(analysis, context.ReferenceLocal) is { } when)
        {
            var culture = settings.CultureInfo;
            var day = when.Date is { } date ? $"{date.ToDateTime(TimeOnly.MinValue).ToString("ddd", culture)}, {date.ToDateTime(TimeOnly.MinValue).ToString("M", culture)}" : null;
            var times = when.Start is { } start
                ? when.End is { } end ? $"{settings.GetTimeString(start.ToTimeSpan())} – {settings.GetTimeString(end.ToTimeSpan())}" : settings.GetTimeString(start.ToTimeSpan())
                : when.Duration is not null ? SmartTextDetails.FormatChip(when.Entities.First(static entity => entity.Value is DurationValue), context) : null;
            var value = string.Join(", ", new[] { day, times }.Where(static part => !string.IsNullOrEmpty(part)));

            if (value.Length > 0)
            {
                items.Add(new SuggestionItem(
                    SuggestionField.When,
                    Translator.SmartSuggestion_When,
                    value,
                    SmartTextDetails.SourceOf(text, when.Entities),
                    when.Entities.Min(static entity => entity.Confidence))
                {
                    Entities = when.Entities
                });
            }
        }

        if (analysis.Entities.FirstOrDefault(static entity => entity.Kind == EntityKind.Location) is { } place)
        {
            items.Add(new SuggestionItem(
                SuggestionField.Location,
                Translator.QuickEventDialog_Location,
                place.Normalized ?? place.Text.Trim(),
                place.Text,
                place.Confidence)
            {
                Entities = [place]
            });
        }

        return ValueTask.FromResult<IReadOnlyList<SuggestionItem>?>(items);
    }

    private void OnQuickEventPillChanged(SuggestionPillViewModel pill)
    {
        if (!pill.IsApplied)
        {
            if (_quickEventRestore.Remove(pill, out var restore))
                restore();

            return;
        }

        switch (pill.Field)
        {
            case SuggestionField.When:
                ApplyQuickEventWhen(pill);
                break;
            case SuggestionField.Location:
                var previousLocation = Location;
                Location = pill.Text;
                _quickEventRestore[pill] = () => Location = previousLocation;
                break;
        }
    }

    private void ApplyQuickEventWhen(SuggestionPillViewModel pill)
    {
        if (SelectedQuickEventDate is not DateTime current || CurrentSettings is not { } settings || QuickEventPills.Analysis is not { } analysis
            || ReadQuickEventWhen(analysis, DateTime.Now) is not { } when)
        {
            return;
        }

        var previousDate = SelectedQuickEventDate;
        var previousEndDate = SelectedQuickEventEndDate;
        var wasAllDay = IsAllDay;
        var previousStart = SelectedStartTimeString;
        var previousEnd = SelectedEndTimeString;

        var day = when.Date?.ToDateTime(TimeOnly.MinValue) ?? current.Date;
        var currentLength = !IsAllDay && QuickEventSelectionEnd is DateTime currentEnd && currentEnd > current ? currentEnd - current : QuickEventDefaultDuration;

        DateTime? start = null;
        DateTime? end = null;

        if (when.Start is { } startTime)
        {
            start = day.Add(startTime.ToTimeSpan());
            end = when.End is { } endTime
                ? day.Add(endTime.ToTimeSpan())
                : start.Value.Add(when.Duration is { } length && length > TimeSpan.Zero ? length : currentLength);
        }
        else if (when.Duration is { } duration && duration > TimeSpan.Zero && !IsAllDay)
        {
            start = day.Add(current.TimeOfDay);
            end = start.Value.Add(duration);
        }

        if (start is { } eventStart && end is { } eventEnd)
        {
            if (eventEnd <= eventStart)
                eventEnd = eventEnd.AddDays(1);

            SelectedQuickEventDate = eventStart;
            SelectQuickEventTimeRange(eventStart.TimeOfDay, eventEnd.TimeOfDay);
            SelectedQuickEventEndDate = eventEnd.Date;
        }
        else
        {
            // Only a day: the selected times move to it.
            var shift = day - current.Date;
            SelectedQuickEventDate = current.Add(shift);
            if (SelectedQuickEventEndDate is DateTime endDate)
                SelectedQuickEventEndDate = endDate.Add(shift);
        }

        _quickEventRestore[pill] = () =>
        {
            if (SelectedQuickEventDate is null)
                return;

            SelectedQuickEventDate = previousDate;
            SelectedStartTimeString = previousStart;
            SelectedEndTimeString = previousEnd;
            IsAllDay = wasAllDay;
            SelectedQuickEventEndDate = previousEndDate;
        };
    }

    /// <summary>The title without the words of the turned-on pills, while the title is still the text they were read from.</summary>
    private string GetQuickEventTitle()
    {
        var title = EventName ?? string.Empty;
        var pills = QuickEventPills;
        var applied = pills.Applied.ToList();

        _quickEventRestore.Clear();

        if (applied.Count == 0 || !string.Equals(pills.AnalyzedText, title, StringComparison.Ordinal))
            return title;

        return SmartTextDetails.RemoveSpans(title, applied.SelectMany(static pill => pill.Item.Entities));
    }

    private static QuickEventWhen? ReadQuickEventWhen(TextAnalysis analysis, DateTime referenceLocal)
    {
        var entities = new List<TextEntity>(3);
        var dateEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DateValue or DateRangeValue);
        DateOnly? date = dateEntity?.Value switch
        {
            DateValue value => value.Date,
            DateRangeValue days => days.Start,
            _ => null
        };

        if (dateEntity is not null)
            entities.Add(dateEntity);

        TimeOnly? start = null;
        TimeOnly? end = null;
        TimeSpan? duration = null;

        if (analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeRangeValue) is { Value: TimeRangeValue range } rangeEntity)
        {
            (start, end) = SmartTextDetails.ResolveTimeRange(range, referenceLocal);
            entities.Add(rangeEntity);
        }
        else if (analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeValue { Time: not null }) is { Value: TimeValue time } timeEntity)
        {
            start = SmartTextDetails.ResolveTime(time, date is not null, referenceLocal);
            entities.Add(timeEntity);
        }

        if (end is null && analysis.Entities.FirstOrDefault(static entity => entity.Value is DurationValue) is { Value: DurationValue length } durationEntity)
        {
            duration = length.Duration;
            entities.Add(durationEntity);
        }

        if (entities.Count == 0)
            return null;

        entities.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        return new QuickEventWhen(date, start, end, duration, entities);
    }

    private sealed record QuickEventWhen(DateOnly? Date, TimeOnly? Start, TimeOnly? End, TimeSpan? Duration, List<TextEntity> Entities);
}
