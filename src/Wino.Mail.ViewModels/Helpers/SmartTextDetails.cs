#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Wino.AI;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Tasks;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.ViewModels.Helpers;

/// <summary>
/// What a quick add box recognized, read the same way by every page and head: the chip labels and the title without
/// the recognized details. The Wino.AI analysis itself is never shown verbatim.
/// </summary>
public static class SmartTextDetails
{
    private static readonly HashSet<EntityKind> TitleKinds =
    [
        EntityKind.Date, EntityKind.Time, EntityKind.DateRange, EntityKind.TimeRange,
        EntityKind.Duration, EntityKind.Recurrence, EntityKind.Priority
    ];

    /// <summary>The label of a recognized detail, or null to show the recognized text itself.</summary>
    public static string? FormatChip(TextEntity entity, AnalysisContext context)
    {
        var culture = CultureInfo.CurrentCulture;
        return entity.Value switch
        {
            DateValue date => FormatDate(date.Date, context, culture),
            TimeValue { Time: { } time } => FormatTime(time, context, culture),
            DateRangeValue range => $"{FormatDate(range.Start, context, culture)} – {FormatDate(range.End, context, culture)}",
            TimeRangeValue range => $"{FormatTime(range.Start, context, culture)} – {FormatTime(range.End, context, culture)}",
            DurationValue duration => FormatDuration(duration.Duration),
            RecurrenceValue recurrence => TaskRecurrenceRule.Describe(recurrence.RRule, culture),
            _ when entity.Kind == EntityKind.Priority => Translator.ToDoPage_Important,
            _ => null
        };
    }

    /// <summary>
    /// The title to save: the model's clean title, or the text without the recognized dates, times, durations,
    /// recurrence and priority when a removed chip cleared it, or the raw text when nothing was recognized.
    /// <paramref name="withoutLocation"/> also takes the place out, for events whose place moves to the location field.
    /// </summary>
    public static string ResolveTitle(string text, TextAnalysis analysis, bool withoutLocation = false)
    {
        var raw = (text ?? string.Empty).Trim();
        var removesLocation = withoutLocation && analysis.Entities.Any(static entity => entity.Kind == EntityKind.Location);
        if (!removesLocation && !string.IsNullOrWhiteSpace(analysis.CleanTitle))
            return analysis.CleanTitle.Trim();

        var spans = analysis.Entities
            .Where(entity => TitleKinds.Contains(entity.Kind) || (removesLocation && entity.Kind == EntityKind.Location))
            .OrderByDescending(entity => entity.Start)
            .ToList();
        if (spans.Count == 0 || text is null)
            return raw;

        var builder = new StringBuilder(text);
        foreach (var span in spans)
        {
            if (span.Start >= 0 && span.End <= builder.Length && span.End > span.Start)
                builder.Remove(span.Start, span.End - span.Start);
        }

        var title = string.Join(' ', builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', ',', ';', ':', '-', '.');
        return string.IsNullOrWhiteSpace(title) ? raw : title;
    }

    /// <summary>
    /// The task fields a quick add text sets, limited to what the list's provider stores: Google Tasks keeps a due day
    /// only, so it gets no time, recurrence or importance. A time or recurrence without a date falls on the reference day.
    /// </summary>
    public static QuickAddTaskFields ReadTaskFields(string text, TextAnalysis analysis, TaskCapabilities capabilities, DateTime referenceLocal)
        => ReadTaskParts(text, analysis, capabilities, referenceLocal).Fields;

    /// <summary>
    /// The details a quick add text sets on a new task, one per field: When (date and time as one detail), Repeat,
    /// Priority, then Title (the text without the recognized words). Null when the text sets nothing.
    /// <paramref name="includeDue"/> is false when the user already picked a due date, which wins.
    /// </summary>
    public static List<SuggestionItem>? BuildTaskItems(
        string text,
        TextAnalysis analysis,
        TaskCapabilities capabilities,
        AnalysisContext context,
        bool includeDue,
        out QuickAddTaskFields fields)
    {
        var parts = ReadTaskParts(text, analysis, capabilities, context.ReferenceLocal);
        fields = parts.Fields;

        var culture = CultureInfo.CurrentCulture;
        var items = new List<SuggestionItem>(4);

        if (includeDue && fields.DueDate is DateTime dueDate && (parts.Date is not null || parts.Time is not null))
        {
            var due = FormatDate(DateOnly.FromDateTime(dueDate), context, culture);
            if (fields.DueTime is TimeOnly dueTime)
                due = $"{due}, {FormatTime(dueTime, context, culture)}";

            // Without a written date the day comes from the recurrence ("every Monday at 7pm"), so its words are the source too.
            var day = parts.Date ?? (fields.Recurrence is not null ? parts.Recurrence : null);
            var used = new[] { day, parts.Time }.OfType<TextEntity>().OrderBy(static entity => entity.Start).ToList();
            items.Add(Item(SuggestionField.When, Translator.ToDoPage_DueDate, due, SourceOf(text, used), used));
        }

        if (fields.Recurrence is not null && parts.Recurrence is { } recurrence)
        {
            items.Add(Item(
                SuggestionField.Repeat,
                Translator.ToDoPage_Repeat,
                TaskRecurrenceRule.Describe(fields.Recurrence, culture),
                recurrence.Text,
                [recurrence]));
        }

        if (fields.IsImportant && parts.Priority is { } priority)
            items.Add(Item(SuggestionField.Priority, Translator.SmartSuggestion_Priority, Translator.ToDoPage_Important, priority.Text, [priority]));

        if (items.Count == 0)
            return null;

        if (!string.Equals(fields.Title, (text ?? string.Empty).Trim(), StringComparison.Ordinal))
            items.Add(new SuggestionItem(SuggestionField.Title, Translator.SmartSuggestion_Title, fields.Title, string.Empty, 1f));

        return items;
    }

    /// <summary>
    /// A bare hour ("at 8", <see cref="TimeValue.AmPmInferred"/>) read the way people mean it: 1 to 6 is afternoon; 7 to
    /// 11 is morning, unless that hour already passed today and no date was written, then evening; 12 is noon.
    /// A time with am/pm, a part of day or a 24-hour form is kept as written.
    /// </summary>
    public static TimeOnly ResolveTime(TimeValue value, bool hasDate, DateTime referenceLocal)
    {
        if (value.Time is not TimeOnly time)
            return default;

        if (!value.AmPmInferred || value.Part is not null || time.Hour is 0 or > 12)
            return time;

        if (time.Hour is >= 1 and <= 6)
            return time.AddHours(12);

        if (time.Hour is >= 7 and <= 11 && !hasDate && TimeOnly.FromDateTime(referenceLocal) > time)
            return time.AddHours(12);

        return time;
    }

    /// <summary>
    /// A bare range ("2 to 4", <see cref="TimeRangeValue.AmPmInferred"/>) read like a bare hour: the start by
    /// <see cref="ResolveTime"/> as if a date was written, the end in the same half of the day or the next one after the
    /// start ("11 to 1" is 11:00 to 13:00).
    /// </summary>
    public static (TimeOnly Start, TimeOnly End) ResolveTimeRange(TimeRangeValue range, DateTime referenceLocal)
    {
        if (!range.AmPmInferred || range.Start.Hour is 0 or > 12 || range.End.Hour is 0 or > 12)
            return (range.Start, range.End);

        var start = ResolveTime(new TimeValue(range.Start, null, AmPmInferred: true), hasDate: true, referenceLocal);
        var end = range.End;

        if (start.Hour >= 12 && end.Hour < 12)
            end = end.AddHours(12);
        else if (end <= start && end.Hour < 12)
            end = end.AddHours(12);

        return (start, end);
    }

    private static QuickAddTaskParts ReadTaskParts(string text, TextAnalysis analysis, TaskCapabilities capabilities, DateTime referenceLocal)
    {
        var dateEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is DateValue or DateRangeValue);
        var timeEntity = analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeValue { Time: not null })
            ?? analysis.Entities.FirstOrDefault(static entity => entity.Value is TimeRangeValue);
        var recurrenceEntity = capabilities.SupportsRecurrence
            ? analysis.Entities.FirstOrDefault(static entity => entity.Value is RecurrenceValue)
            : null;
        var priorityEntity = capabilities.SupportsImportance
            ? analysis.Entities.FirstOrDefault(static entity => entity.Kind == EntityKind.Priority)
            : null;

        DateOnly? date = dateEntity?.Value switch
        {
            DateValue value => value.Date,
            DateRangeValue range => range.Start,
            _ => null
        };

        var recurrence = recurrenceEntity?.Value is RecurrenceValue rule ? TaskFields.NormalizeRecurrence(rule.RRule) : null;

        // A recurrence names its days, so "every monday at 9" is not about whether 9 passed today.
        TimeOnly? time = timeEntity?.Value switch
        {
            TimeValue value => ResolveTime(value, date is not null || recurrence is not null, referenceLocal),
            TimeRangeValue range => range.Start,
            _ => null
        };

        var dueTime = capabilities.SupportsReminder ? time : null;
        if (dueTime is null)
            timeEntity = null;

        if (date is null && recurrence is not null)
            date = FirstOccurrence(recurrence, DateOnly.FromDateTime(referenceLocal));

        if (date is null && dueTime is not null)
            date = DateOnly.FromDateTime(referenceLocal);

        var fields = new QuickAddTaskFields(
            ResolveTitle(text, analysis),
            date?.ToDateTime(TimeOnly.MinValue),
            dueTime,
            recurrence,
            priorityEntity is not null);

        return new QuickAddTaskParts(fields, dateEntity, timeEntity, recurrence is null ? null : recurrenceEntity, priorityEntity);
    }

    /// <summary>
    /// The first day a recurrence written without a date falls on, from <paramref name="reference"/> on: "every monday"
    /// typed on a Wednesday starts next Monday, "every month on the 15th" on the next 15th. Other rules start on the
    /// reference day.
    /// </summary>
    public static DateOnly FirstOccurrence(string recurrence, DateOnly reference)
    {
        if (TaskRecurrenceRule.Parse(recurrence) is not { } rule)
            return reference;

        switch (rule.Frequency)
        {
            case TaskRecurrenceFrequency.Weekly when rule.WeekDays.Count > 0:
                for (var offset = 0; offset < 7; offset++)
                {
                    var candidate = reference.AddDays(offset);
                    if (rule.WeekDays.Contains(candidate.DayOfWeek))
                        return candidate;
                }

                return reference;
            case TaskRecurrenceFrequency.Monthly when rule.MonthDay is int monthDay:
                for (var months = 0; months < 12; months++)
                {
                    var month = reference.AddMonths(months);
                    if (monthDay > DateTime.DaysInMonth(month.Year, month.Month))
                        continue;

                    var candidate = new DateOnly(month.Year, month.Month, monthDay);
                    if (candidate >= reference)
                        return candidate;
                }

                return reference;
            case TaskRecurrenceFrequency.Yearly when rule.Month is int yearMonth:
                for (var years = 0; years < 8; years++)
                {
                    var year = reference.Year + years;
                    var day = rule.MonthDay ?? reference.Day;
                    if (day > DateTime.DaysInMonth(year, yearMonth))
                        continue;

                    var candidate = new DateOnly(year, yearMonth, day);
                    if (candidate >= reference)
                        return candidate;
                }

                return reference;
            default:
                return reference;
        }
    }

    private static SuggestionItem Item(SuggestionField field, string label, string value, string source, List<TextEntity> entities)
        => new(
            field,
            label,
            value,
            source,
            entities.Count == 0 ? 1f : entities.Min(static entity => entity.Confidence))
        {
            Entities = entities
        };

    /// <summary>
    /// The text without the given recognized words, with the spaces and punctuation they leave tidied; the text itself
    /// when that would leave nothing.
    /// </summary>
    public static string RemoveSpans(string text, IEnumerable<TextEntity> entities)
    {
        var raw = (text ?? string.Empty).Trim();
        if (text is null)
            return raw;

        // Words written next to each other leave together with what stands between them ("tomorrow at 8 PM").
        var spans = new List<(int Start, int End)>();
        foreach (var entity in entities.Where(entity => entity.Start >= 0 && entity.End <= text.Length && entity.End > entity.Start).OrderBy(static entity => entity.Start))
        {
            if (spans.Count > 0 && DetectedDateMapping.AreAdjacent(spans[^1].End, entity.Start) && !text.AsSpan(spans[^1].End, entity.Start - spans[^1].End).ContainsAny('\n', '\r'))
                spans[^1] = (spans[^1].Start, Math.Max(spans[^1].End, entity.End));
            else if (spans.Count > 0 && entity.Start < spans[^1].End)
                spans[^1] = (spans[^1].Start, Math.Max(spans[^1].End, entity.End));
            else
                spans.Add((entity.Start, entity.End));
        }

        if (spans.Count == 0)
            return raw;

        var builder = new StringBuilder(text);
        for (var i = spans.Count - 1; i >= 0; i--)
            builder.Remove(spans[i].Start, spans[i].End - spans[i].Start);

        var title = string.Join(' ', builder.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', ',', ';', ':', '-', '.');
        return string.IsNullOrWhiteSpace(title) ? raw : title;
    }

    /// <summary>The typed words a detail came from: one span when they sit close together ("8 PM tomorrow"), else each joined.</summary>
    public static string SourceOf(string text, List<TextEntity> entities)
    {
        if (entities.Count == 0)
            return string.Empty;

        var start = entities.Min(static entity => entity.Start);
        var end = entities.Max(static entity => entity.End);
        if (start >= 0 && end <= text.Length && end > start && end - start <= 40)
            return text[start..end].Trim();

        return string.Join(" … ", entities.OrderBy(static entity => entity.Start).Select(static entity => entity.Text.Trim()));
    }

    public static string Label(string name, string value)
        => string.Format(CultureInfo.CurrentCulture, Translator.SmartSuggestion_LabeledFormat, name, value);

    public static string Join(IEnumerable<string> parts) => string.Join(" · ", parts);

    /// <summary>The lowest confidence among the recognized details of the given kinds; 0 when there is none.</summary>
    public static float Confidence(TextAnalysis analysis, params EntityKind[] kinds)
    {
        var confidences = analysis.Entities.Where(entity => kinds.Contains(entity.Kind)).Select(entity => entity.Confidence).ToList();
        return confidences.Count == 0 ? 0 : confidences.Min();
    }

    /// <summary>The value of the first recognized detail of a kind that has one.</summary>
    public static T? First<T>(TextAnalysis analysis) where T : EntityValue
        => analysis.Entities.Select(entity => entity.Value).OfType<T>().FirstOrDefault();

    public static bool Has(TextAnalysis analysis, EntityKind kind)
        => analysis.Entities.Any(entity => entity.Kind == kind);

    private static string FormatDate(DateOnly date, AnalysisContext context, CultureInfo culture)
    {
        var days = date.DayNumber - DateOnly.FromDateTime(context.ReferenceLocal).DayNumber;
        if (days == 0)
            return Translator.Today;

        if (days == 1)
            return Translator.ToDoPage_DuePresetTomorrow;

        var value = date.ToDateTime(TimeOnly.MinValue);
        return $"{value.ToString("ddd", culture)}, {value.ToString("M", culture)}";
    }

    private static string FormatTime(TimeOnly time, AnalysisContext context, CultureInfo culture)
        => time.ToString(context.Uses24HourClock ? "HH:mm" : "h:mm tt", culture);

    private static string FormatDuration(TimeSpan duration)
    {
        var hours = (int)duration.TotalHours;
        var minutes = duration.Minutes;
        if (hours == 0)
            return $"{minutes} min";

        return minutes == 0 ? $"{hours} h" : $"{hours} h {minutes} min";
    }
}

/// <summary>The fields a quick add text sets on a new task. <see cref="DueTime"/> becomes the reminder.</summary>
public sealed record QuickAddTaskFields(string Title, DateTime? DueDate, TimeOnly? DueTime, string? Recurrence, bool IsImportant)
{
    /// <summary>Only the accepted fields. Repeat keeps its start day even without When, because a recurrence needs one.</summary>
    public QuickAddTaskFields Limit(IReadOnlySet<SuggestionField> accepted, string rawTitle)
    {
        var when = accepted.Contains(SuggestionField.When);
        var repeat = accepted.Contains(SuggestionField.Repeat) && Recurrence is not null;

        return new QuickAddTaskFields(
            accepted.Contains(SuggestionField.Title) ? Title : rawTitle,
            when || repeat ? DueDate : null,
            when ? DueTime : null,
            repeat ? Recurrence : null,
            accepted.Contains(SuggestionField.Priority) && IsImportant);
    }
}

internal sealed record QuickAddTaskParts(QuickAddTaskFields Fields, TextEntity? Date, TextEntity? Time, TextEntity? Recurrence, TextEntity? Priority);
