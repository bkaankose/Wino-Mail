#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Calendar.Scheduling;

/// <summary>
/// Finds times for a meeting in the user's working hours, in order of time from the event's own date on. Every
/// platform and provider uses it; servers are only asked for busy periods.
/// </summary>
public static class FreeSlotCalculator
{
    private static readonly TimeSpan CandidateStep = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Returns up to <see cref="FreeSlotRequest.MaximumCount"/> times that are free for all required participants and do
    /// not overlap each other. When there is none, returns the single time with the fewest conflicts.
    /// </summary>
    public static List<FreeSlot> FindSlots(FreeSlotRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var slots = new List<FreeSlot>();
        if (request.Duration <= TimeSpan.Zero)
            return slots;

        FreeSlot? fewestConflicts = null;
        var fewestRequired = int.MaxValue;
        var lastEnd = DateTimeOffset.MinValue;

        foreach (var (start, end) in EnumerateCandidates(request))
        {
            if (start < request.Now)
                continue;

            var busyKeys = new List<string>();
            var requiredConflicts = 0;

            foreach (var participant in request.Participants)
            {
                if (!participant.IsBusy(start, end))
                    continue;

                busyKeys.Add(participant.Key);
                if (participant.IsRequired)
                    requiredConflicts++;
            }

            var slot = new FreeSlot { Start = start, End = end, IsFreeForRequired = requiredConflicts == 0, BusyKeys = busyKeys };

            if (requiredConflicts == 0)
            {
                if (start < lastEnd)
                    continue;

                slots.Add(slot);
                lastEnd = end;

                if (slots.Count >= request.MaximumCount)
                    break;
            }
            else if (requiredConflicts < fewestRequired
                     || (requiredConflicts == fewestRequired && busyKeys.Count < fewestConflicts!.BusyKeys.Count))
            {
                fewestConflicts = slot;
                fewestRequired = requiredConflicts;
            }
        }

        if (slots.Count == 0 && fewestConflicts != null)
            slots.Add(fewestConflicts);

        return slots;
    }

    /// <summary>The parts of a range in which no required participant is busy.</summary>
    public static List<(DateTimeOffset Start, DateTimeOffset End)> FindFreeRanges(
        IReadOnlyList<SchedulingParticipant> participants,
        DateTimeOffset start,
        DateTimeOffset end)
    {
        var busy = new List<CalendarBusyPeriod>();
        foreach (var participant in participants)
        {
            if (!participant.IsRequired)
                continue;

            foreach (var period in participant.BusyPeriods)
            {
                if (period.Blocks && period.Overlaps(start, end))
                    busy.Add(period);
            }
        }

        busy.Sort(static (left, right) => left.Start.CompareTo(right.Start));

        var ranges = new List<(DateTimeOffset, DateTimeOffset)>();
        var cursor = start;

        foreach (var period in busy)
        {
            if (period.Start > cursor)
                ranges.Add((cursor, period.Start));

            if (period.End > cursor)
                cursor = period.End;
        }

        if (cursor < end)
            ranges.Add((cursor, end));

        return ranges;
    }

    /// <summary>
    /// The instant of a wall-clock time. A time the clock skips in spring moves forward by the skipped hour; a time that
    /// happens twice in autumn is the first one.
    /// </summary>
    public static DateTimeOffset ToInstant(DateTime wallClock, TimeZoneInfo timeZone)
    {
        var local = DateTime.SpecifyKind(wallClock, DateTimeKind.Unspecified);

        if (timeZone.IsInvalidTime(local))
            return new DateTimeOffset(local, timeZone.GetUtcOffset(local.AddDays(-1)));

        if (timeZone.IsAmbiguousTime(local))
        {
            var offsets = timeZone.GetAmbiguousTimeOffsets(local);
            return new DateTimeOffset(local, offsets[0] > offsets[1] ? offsets[0] : offsets[1]);
        }

        return new DateTimeOffset(local, timeZone.GetUtcOffset(local));
    }

    private static IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> EnumerateCandidates(FreeSlotRequest request)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(request.Now, request.EventTimeZone).DateTime);
        var firstDate = request.BaseDate > today ? request.BaseDate : today;
        var lastDate = firstDate.AddDays(request.LookAheadDays - 1);

        // An all-day event has no zone: it covers the days of whoever looks at it, so the user's own days count.
        if (request.IsAllDay)
        {
            var dayCount = Math.Max(1, (int)Math.Round(request.Duration.TotalDays));

            for (var date = firstDate; date <= lastDate; date = date.AddDays(1))
            {
                if (date != request.BaseDate && !request.WorkingHours.Days.Contains(date.DayOfWeek))
                    continue;

                yield return (
                    ToInstant(date.ToDateTime(TimeOnly.MinValue), request.WorkTimeZone),
                    ToInstant(date.AddDays(dayCount).ToDateTime(TimeOnly.MinValue), request.WorkTimeZone));
            }

            yield break;
        }

        // Working days are the user's days, while the event's date is in the event's zone. The two can differ by a day.
        for (var date = firstDate.AddDays(-1); date <= lastDate.AddDays(1); date = date.AddDays(1))
        {
            if (date != request.BaseDate && !request.WorkingHours.Days.Contains(date.DayOfWeek))
                continue;

            var midnight = date.ToDateTime(TimeOnly.MinValue);
            var windowStart = ToInstant(midnight + request.WorkingHours.Start, request.WorkTimeZone);
            var windowEnd = ToInstant(midnight + request.WorkingHours.End, request.WorkTimeZone);
            var isLongerThanDay = request.Duration > windowEnd - windowStart;

            for (var start = windowStart; isLongerThanDay ? start == windowStart : start + request.Duration <= windowEnd; start += CandidateStep)
            {
                var eventDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(start, request.EventTimeZone).DateTime);
                if (eventDate >= firstDate && eventDate <= lastDate)
                    yield return (start, start + request.Duration);
            }
        }
    }
}
