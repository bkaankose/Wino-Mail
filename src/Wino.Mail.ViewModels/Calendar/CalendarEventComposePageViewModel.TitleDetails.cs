#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Tasks;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Helpers;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Services.Interfaces;

namespace Wino.Mail.ViewModels.Calendar;

/// <summary>
/// The event editor reads a day, a time or time range, a duration, a place and a repeat out of a typed title. For a new
/// event sure details fill the start, end, location and repeat at once; an event that already exists only gets them
/// offered ("Did you mean …?"), because existing data is never changed on its own. A field the user changed by hand is
/// never filled, and only a title the user typed on this page is read, not the one the page opened with.
/// </summary>
public partial class CalendarEventComposePageViewModel
{
    /// <summary>Just below sure, so a detail for an existing event is offered and never filled on its own.</summary>
    private const float ExistingEventConfidence = SmartSuggestionSource.SureConfidence - 0.01f;

    private bool _isTitleDetailsArmed;
    private bool _isApplyingTitleDetails;
    private bool _composeTimesEdited;
    private bool _composeLocationEdited;
    private bool _composeRepeatEdited;
    private string _baselineLocation = string.Empty;
    private bool _baselineHasRepeat;

    /// <summary>Wino's local models for the editor; null where the head shows no suggestions.</summary>
    public ILocalAiService? LocalAi { get; }

    /// <summary>What the typed title says about the event's time, place and repeat.</summary>
    public SmartSuggestionSource TitleSuggestions { get; }

    partial void OnTitleChanged(string value)
    {
        if (_isTitleDetailsArmed)
            TitleSuggestions.TextChanged(value);
    }

    partial void OnLocationChanged(string value)
    {
        if (!_isTitleDetailsArmed || _isApplyingTitleDetails || _composeLocationEdited)
            return;

        _composeLocationEdited = true;
        TitleSuggestions.ValueChanged();
    }

    /// <summary>The page is filled from its arguments or the edited event: from now on only what the user types is read.</summary>
    private void ArmTitleDetails()
    {
        _composeTimesEdited = false;
        _composeLocationEdited = false;
        _composeRepeatEdited = false;
        _baselineLocation = Location ?? string.Empty;
        _baselineHasRepeat = SelectedRepeatOption is { Kind: not CalendarComposeRepeatKind.None };
        TitleSuggestions.Reset();
        _isTitleDetailsArmed = true;
    }

    private void DisarmTitleDetails()
    {
        _isTitleDetailsArmed = false;
        TitleSuggestions.Reset();
    }

    private void NoteComposeTimesEdited()
    {
        if (!_isTitleDetailsArmed || _isApplyingTitleDetails || _isSyncingDateRange || _composeTimesEdited)
            return;

        _composeTimesEdited = true;
        TitleSuggestions.ValueChanged();
    }

    private void NoteComposeRepeatEdited()
    {
        if (!_isTitleDetailsArmed || _isApplyingTitleDetails || _isApplyingRecurrence || _composeRepeatEdited)
            return;

        _composeRepeatEdited = true;
        TitleSuggestions.ValueChanged();
    }

    /// <summary>The title to save: without the recognized words while the shortened title is accepted.</summary>
    private string GetComposeTitle()
    {
        var title = Title ?? string.Empty;
        if (TitleSuggestions is { IsApplied: true, Analysis: { } analysis } &&
            TitleSuggestions.AppliedFields.Contains(SuggestionField.Title) &&
            string.Equals(TitleSuggestions.AnalyzedText, title, StringComparison.Ordinal))
        {
            return SmartTextDetails.ResolveTitle(title, analysis, TitleSuggestions.AppliedFields.Contains(SuggestionField.Location)).Trim();
        }

        return title.Trim();
    }

    private ValueTask<SmartSuggestionProposal?> ProposeTitleDetailsAsync(string text, TextAnalysis analysis)
        => ValueTask.FromResult(BuildTitleProposal(text, analysis));

    private SmartSuggestionProposal? BuildTitleProposal(string text, TextAnalysis analysis)
    {
        if (!_isTitleDetailsArmed || LocalAi is not { } localAi || analysis.Entities.Count == 0)
            return null;

        var context = localAi.CreateContext();
        var now = context.ReferenceLocal;
        var culture = CultureInfo.CurrentCulture;
        var isExisting = IsEditMode;
        var items = new List<SuggestionItem>(4);

        var recurrenceEntity = CanEditRecurrence && !_composeRepeatEdited && (isExisting || !_baselineHasRepeat)
            ? analysis.Entities.FirstOrDefault(static entity => entity.Value is RecurrenceValue)
            : null;
        var rrule = recurrenceEntity?.Value is RecurrenceValue recurrenceValue ? TaskFields.NormalizeRecurrence(recurrenceValue.RRule) : null;
        CalendarRecurrenceRule? recurrenceRule = null;
        if (rrule is null || !CalendarRecurrenceRuleParser.TryParse(rrule, out recurrenceRule) || recurrenceRule is null)
        {
            recurrenceEntity = null;
            rrule = null;
        }

        var times = ReadComposeTimes(analysis, now, rrule, recurrenceEntity);
        DateTime start = default;
        DateTime end = default;

        if (times is { } when)
        {
            (start, end) = (when.Start, when.End);
            var source = SmartTextDetails.SourceOf(text, when.Entities);
            var dayText = FormatComposeDay(start, now, culture);
            var valueText = when.KeepsTimes
                ? dayText
                : $"{dayText}, {FormatComposeTime(start)} – {FormatComposeTime(end)}";

            items.Add(new SuggestionItem(
                SuggestionField.When,
                Translator.SmartSuggestion_When,
                valueText,
                source,
                Cap(when.Entities.Min(static entity => entity.Confidence), isExisting),
                SuggestionMuteStore.CreateKey(AnalyzerProfile.QuickAdd, SuggestionField.When, source)));
        }

        var place = !_composeLocationEdited && (isExisting || string.IsNullOrWhiteSpace(_baselineLocation))
            ? analysis.Entities.FirstOrDefault(static entity => entity.Kind == EntityKind.Location && !string.IsNullOrWhiteSpace(entity.Text))
            : null;
        if (place is not null)
        {
            items.Add(new SuggestionItem(
                SuggestionField.Location,
                Translator.SmartSuggestion_Location,
                (place.Normalized ?? place.Text).Trim(),
                place.Text.Trim(),
                Cap(place.Confidence, isExisting),
                SuggestionMuteStore.CreateKey(AnalyzerProfile.QuickAdd, SuggestionField.Location, place.Text)));
        }

        if (recurrenceEntity is not null && recurrenceRule is not null)
        {
            items.Add(new SuggestionItem(
                SuggestionField.Repeat,
                Translator.SmartSuggestion_Repeat,
                TaskRecurrenceRule.Describe(rrule, culture),
                recurrenceEntity.Text.Trim(),
                Cap(recurrenceEntity.Confidence, isExisting),
                SuggestionMuteStore.CreateKey(AnalyzerProfile.QuickAdd, SuggestionField.Repeat, recurrenceEntity.Text)));
        }

        if (items.Count == 0)
            return null;

        var title = SmartTextDetails.ResolveTitle(text, analysis, place is not null);
        if (!string.IsNullOrWhiteSpace(title) && !string.Equals(title, text.Trim(), StringComparison.Ordinal))
            items.Add(new SuggestionItem(SuggestionField.Title, Translator.SmartSuggestion_Title, title, string.Empty, isExisting ? ExistingEventConfidence : 1f, string.Empty));

        var location = place is null ? null : (place.Normalized ?? place.Text).Trim();
        var draft = recurrenceRule is null
            ? null
            : new CalendarEventRecurrenceDraft
            {
                Frequency = recurrenceRule.Frequency,
                Interval = recurrenceRule.Interval,
                Weekdays = [.. recurrenceRule.Days],
                EndDate = recurrenceRule.Until?.LocalDateTime.Date
            };
        var keepsTimes = times?.KeepsTimes == true;

        return SmartSuggestionProposal.Create(items, fields => ApplyTitleDetails(fields, start, end, keepsTimes, location, draft));
    }

    private Action ApplyTitleDetails(IReadOnlySet<SuggestionField> fields, DateTime start, DateTime end, bool keepsTimes, string? location, CalendarEventRecurrenceDraft? draft)
    {
        var undo = new List<Action>(3);

        _isApplyingTitleDetails = true;
        try
        {
            if (fields.Contains(SuggestionField.When) && start != default)
            {
                var previousStart = GetEffectiveStartDateTime();
                var previousEnd = GetEffectiveEndDateTime();
                var wasAllDay = IsAllDay;

                if (keepsTimes)
                {
                    var shift = start.Date - previousStart.Date;
                    ApplyDateRange(previousStart.Add(shift), previousEnd.Add(shift), wasAllDay);
                }
                else
                {
                    ApplyDateRange(start, end, false);
                }

                undo.Add(() => ApplyDateRange(previousStart, previousEnd, wasAllDay));
            }

            if (fields.Contains(SuggestionField.Location) && location is not null)
            {
                var previousLocation = Location;
                Location = location;
                undo.Add(() => Location = previousLocation);
            }

            if (fields.Contains(SuggestionField.Repeat) && draft is not null)
            {
                var hadRepeat = SelectedRepeatOption is { Kind: not CalendarComposeRepeatKind.None };
                var previousSignature = GetRecurrenceInputSignature();
                ApplyImportedRecurrence(draft);
                undo.Add(() =>
                {
                    // Only a repeat that was off is filled for a new event, so taking it back turns it off again.
                    // For an existing event the stored rule is read again from the item.
                    if (!hadRepeat)
                        TurnOffRepeat();
                    else if (_editingItem is { } item && !string.Equals(previousSignature, GetRecurrenceInputSignature(), StringComparison.Ordinal))
                        ApplyEditRecurrence(item);
                });
            }
        }
        finally
        {
            _isApplyingTitleDetails = false;
        }

        return () =>
        {
            if (!_isTitleDetailsArmed)
                return;

            _isApplyingTitleDetails = true;
            try
            {
                for (var index = undo.Count - 1; index >= 0; index--)
                    undo[index]();
            }
            finally
            {
                _isApplyingTitleDetails = false;
            }
        };
    }

    /// <summary>
    /// The event's start and end from the title. With times the user set by hand, or a day without a time, only the day
    /// moves (<see cref="ComposeTimes.KeepsTimes"/>). A repeat without a date starts on its first day.
    /// </summary>
    private ComposeTimes? ReadComposeTimes(TextAnalysis analysis, DateTime now, string? rrule, TextEntity? recurrenceEntity)
    {
        var dateEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DateValue or DateRangeValue);
        var rangeEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeRangeValue);
        var timeEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeValue { Time: not null });
        var durationEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DurationValue { Duration.Ticks: > 0 });

        DateOnly? date = dateEntity?.Value switch
        {
            DateValue value => value.Date,
            DateRangeValue range => range.Start,
            _ => null
        };

        var entities = new List<TextEntity>(3);
        if (dateEntity is not null)
            entities.Add(dateEntity);

        if (date is null && rrule is not null && recurrenceEntity is not null)
        {
            date = SmartTextDetails.FirstOccurrence(rrule, DateOnly.FromDateTime(now));
            entities.Add(recurrenceEntity);
        }

        var currentStart = GetEffectiveStartDateTime();
        var currentEnd = GetEffectiveEndDateTime();
        var length = !IsAllDay && currentEnd > currentStart ? currentEnd - currentStart : DefaultEventDuration;
        var day = date?.ToDateTime(TimeOnly.MinValue) ?? currentStart.Date;

        if (!_composeTimesEdited)
        {
            if (rangeEntity?.Value is TimeRangeValue rangeValue)
            {
                var (rangeStart, rangeEnd) = SmartTextDetails.ResolveTimeRange(rangeValue, now);
                var start = day.Add(rangeStart.ToTimeSpan());
                var end = day.Add(rangeEnd.ToTimeSpan());
                if (end <= start)
                    end = end.AddDays(1);

                entities.Add(rangeEntity);
                return new ComposeTimes(start, end, false, entities);
            }

            if (timeEntity?.Value is TimeValue timeValue)
            {
                var start = day.Add(SmartTextDetails.ResolveTime(timeValue, date is not null, now).ToTimeSpan());
                var duration = durationEntity?.Value is DurationValue typed ? typed.Duration : length;
                entities.Add(timeEntity);
                if (durationEntity is not null)
                    entities.Add(durationEntity);

                return new ComposeTimes(start, start.Add(duration), false, entities);
            }

            if (durationEntity?.Value is DurationValue durationValue && !IsAllDay)
            {
                var start = day.Add(currentStart.TimeOfDay);
                entities.Add(durationEntity);
                return new ComposeTimes(start, start.Add(durationValue.Duration), false, entities);
            }
        }

        if (date is DateOnly movedDay && entities.Count > 0 && movedDay.ToDateTime(TimeOnly.MinValue) != currentStart.Date)
            return new ComposeTimes(day.Add(currentStart.TimeOfDay), day.Add(currentStart.TimeOfDay).Add(currentEnd - currentStart), true, entities);

        return null;
    }

    private static float Cap(float confidence, bool isExisting)
        => isExisting ? Math.Min(confidence, ExistingEventConfidence) : confidence;

    private static string FormatComposeDay(DateTime value, DateTime now, CultureInfo culture)
        => (value.Date - now.Date).Days switch
        {
            0 => Translator.Today,
            1 => Translator.ToDoPage_DuePresetTomorrow,
            _ => $"{value.ToString("ddd", culture)}, {value.ToString("M", culture)}"
        };

    private string FormatComposeTime(DateTime value) => CurrentSettings.GetTimeString(value.TimeOfDay);

    private sealed record ComposeTimes(DateTime Start, DateTime End, bool KeepsTimes, List<TextEntity> Entities);
}
