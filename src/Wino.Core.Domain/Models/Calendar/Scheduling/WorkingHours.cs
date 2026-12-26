#nullable enable
using System;
using System.Collections.Generic;

namespace Wino.Core.Domain.Models.Calendar.Scheduling;

/// <summary>The hours in which meetings are suggested: the user's own setting, or weekdays from nine to five.</summary>
public sealed record WorkingHours(HashSet<DayOfWeek> Days, TimeSpan Start, TimeSpan End)
{
    public static WorkingHours Default { get; } = new(
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday],
        TimeSpan.FromHours(9),
        TimeSpan.FromHours(17));

    public static WorkingHours FromSettings(CalendarSettings settings)
    {
        if (!settings.IsWorkingHoursEnabled)
            return Default;

        var hasHours = settings.WorkingHourStart >= TimeSpan.Zero
            && settings.WorkingHourEnd > settings.WorkingHourStart
            && settings.WorkingHourEnd <= TimeSpan.FromDays(1);

        return new WorkingHours(
            settings.WorkingDays is { Count: > 0 } ? [.. settings.WorkingDays] : Default.Days,
            hasHours ? settings.WorkingHourStart : Default.Start,
            hasHours ? settings.WorkingHourEnd : Default.End);
    }
}
