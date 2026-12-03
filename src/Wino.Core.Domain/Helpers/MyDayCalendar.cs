using System;

namespace Wino.Core.Domain.Helpers;

/// <summary>
/// My Day is the user's local calendar day. AccountTask.MyDayDateUtc keeps its column name, but stores the
/// local date the task was added to My Day.
/// </summary>
public static class MyDayCalendar
{
    public static DateTime Today() => Today(DateTime.UtcNow, TimeZoneInfo.Local);

    public static DateTime Today(DateTime utcNow, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone).Date;
    }

    public static bool IsToday(DateTime? myDayDate) => IsToday(myDayDate, DateTime.UtcNow, TimeZoneInfo.Local);

    public static bool IsToday(DateTime? myDayDate, DateTime utcNow, TimeZoneInfo zone)
    {
        if (myDayDate is not { } stored)
            return false;

        var day = stored.Date;
        var localToday = Today(utcNow, zone);
        if (day == localToday)
            return true;

        // Earlier versions stored the UTC date. West of UTC that date runs ahead of the local day in the
        // evening, and only those older writes can hold a date after today, so such a task stays in My Day
        // instead of dropping out. East of UTC the older UTC date is indistinguishable from yesterday's
        // local date, so it is not matched.
        var utcToday = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc).Date;
        return utcToday > localToday && day == utcToday;
    }
}
