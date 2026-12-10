#nullable enable
using System;
using Wino.AI;
using Wino.Core.Domain.Models.Reader;
using Wino.Mail.ViewModels.Suggestions;

namespace Wino.Mail.ViewModels.Helpers;

/// <summary>
/// Turns a date or time the local model found in mail (read or written) into the date the menus act on. Every head
/// and both the reader and the composer read dates this way.
/// </summary>
public static class DetectedDateMapping
{
    /// <summary>A date and a time are one detail when at most this many characters stand between them ("Fri at 3pm", "am 5. um 14 Uhr").</summary>
    public const int MaximumGap = 5;

    /// <summary>
    /// The date for an entity, or null when the model is not sure enough or resolved no value. <paramref name="neighbour"/>
    /// is the value of the entity written right next to it: the time of a date, or the date of a time.
    /// </summary>
    public static MailDetectedDate? ToMailDate(int index, string text, EntityValue? value, float confidence, EntityValue? neighbour, DateTime referenceLocal)
    {
        if (confidence < SuggestionConfidence.MinimumConfidence)
            return null;

        var referenceDay = DateOnly.FromDateTime(referenceLocal);

        switch (value)
        {
            case PairedDateTimeValue pair:
                return pair.First.Value is DateValue
                    ? ToMailDate(index, text, pair.First.Value, confidence, pair.Second.Value, referenceLocal)
                    : ToMailDate(index, text, pair.Second.Value, confidence, pair.First.Value, referenceLocal);
            case DateValue date:
                {
                    var (time, endTime) = TimesOf(neighbour, hasDate: true, referenceLocal);
                    return Create(index, text, date.Date, time, endTime, !date.YearInferred, confidence);
                }
            case DateRangeValue range when range.End >= range.Start:
                return new MailDetectedDate(index, text, range.Start, null, range.End, null, !range.YearInferred, confidence);
            case TimeValue { RelativeOffset: not null } when neighbour is null:
                // "Expires in 10 minutes" counts from when the message was sent; it is no time to add to a calendar.
                return null;
            case TimeValue or TimeRangeValue:
                {
                    var (time, endTime) = TimesOf(value, hasDate: neighbour is DateValue, referenceLocal);
                    if (time is null)
                        return null;

                    return neighbour is DateValue day
                        ? Create(index, text, day.Date, time, endTime, !day.YearInferred, confidence)
                        : Create(index, text, referenceDay, time, endTime, hasYear: true, confidence);
                }
            default:
                return null;
        }
    }

    /// <summary>The time a neighbouring entity gives a date: a time, or the two ends of a time range.</summary>
    private static (TimeOnly? Start, TimeOnly? End) TimesOf(EntityValue? value, bool hasDate, DateTime referenceLocal) => value switch
    {
        TimeValue { Time: not null } time => (SmartTextDetails.ResolveTime(time, hasDate, referenceLocal), null),
        TimeRangeValue range => ResolveRange(range, hasDate, referenceLocal),
        _ => (null, null)
    };

    // A bare range ("2 to 4") reads its start like a bare hour; the end follows it into the afternoon.
    private static (TimeOnly? Start, TimeOnly? End) ResolveRange(TimeRangeValue range, bool hasDate, DateTime referenceLocal)
    {
        if (!range.AmPmInferred)
            return (range.Start, range.End);

        var start = SmartTextDetails.ResolveTime(new TimeValue(range.Start, null, AmPmInferred: true), hasDate, referenceLocal);
        var end = range.End;
        if (start.Hour >= 12 && end.Hour < 12 && end.Hour != 0 && end.AddHours(12) > start)
            end = end.AddHours(12);

        return (start, end);
    }

    private static MailDetectedDate Create(int index, string text, DateOnly date, TimeOnly? time, TimeOnly? endTime, bool hasYear, float confidence)
    {
        // An end before the start ("22:00 - 01:00") is on the next day.
        var endDate = time is { } start && endTime is { } end && end <= start ? date.AddDays(1) : date;
        return new MailDetectedDate(index, text, date, time, endDate, endTime, hasYear, confidence);
    }

    /// <summary>True when the two flat ranges are written next to each other.</summary>
    public static bool AreAdjacent(int firstEnd, int secondStart)
        => secondStart >= firstEnd && secondStart - firstEnd <= MaximumGap;

    /// <summary>True for a date paired with a time, or a time paired with a date.</summary>
    public static bool CanPair(EntityValue? first, EntityValue? second)
        => (first is DateValue && second is TimeValue { Time: not null } or TimeRangeValue)
           || (first is TimeValue { Time: not null } or TimeRangeValue && second is DateValue);
}
