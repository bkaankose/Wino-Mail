using System;
using System.Globalization;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models.Calendar;

/// <summary>
/// Week numbers follow the regional week rule (<see cref="DateTimeFormatInfo.CalendarWeekRule"/>) together with
/// the first day of week the calendar uses, so every day of a displayed week carries the same number.
/// </summary>
public static class CalendarWeekNumber
{
    public static int GetWeekOfYear(DateOnly date, DayOfWeek firstDayOfWeek, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        var rule = culture.DateTimeFormat.CalendarWeekRule;

        if (rule == CalendarWeekRule.FirstFourDayWeek && firstDayOfWeek == DayOfWeek.Monday)
            return ISOWeek.GetWeekOfYear(date.ToDateTime(TimeOnly.MinValue));

        // Calendar.GetWeekOfYear numbers the last days of December as week 53 even when that week belongs to the
        // next year. Asking for the day that decides the week's year gives one number for the whole week.
        var weekStart = date.AddDays(-(((int)date.DayOfWeek - (int)firstDayOfWeek + 7) % 7));
        var decidingDay = rule switch
        {
            CalendarWeekRule.FirstDay => weekStart.AddDays(6),
            CalendarWeekRule.FirstFourDayWeek => weekStart.AddDays(3),
            _ => weekStart
        };

        return culture.Calendar.GetWeekOfYear(decidingDay.ToDateTime(TimeOnly.MinValue), rule, firstDayOfWeek);
    }

    /// <summary>
    /// "CW 49" for a range within one week, "CW 52–1" for one that crosses a week boundary, and empty for the
    /// month view, whose title already names the month.
    /// </summary>
    public static string Format(VisibleDateRange range, DayOfWeek firstDayOfWeek, CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(range);

        if (range.DisplayType == CalendarDisplayType.Month || range.DayCount >= 28)
            return string.Empty;

        var startWeek = GetWeekOfYear(range.StartDate, firstDayOfWeek, culture);
        var endWeek = GetWeekOfYear(range.EndDate, firstDayOfWeek, culture);
        var weeks = startWeek == endWeek
            ? startWeek.ToString(culture)
            : $"{startWeek.ToString(culture)}–{endWeek.ToString(culture)}";

        return string.Format(culture, Translator.Calendar_WeekNumber, weeks);
    }
}
