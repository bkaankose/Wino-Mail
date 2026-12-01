using System;
using System.Globalization;

namespace Wino.Mail.WinUI.Controls.Calendar;

public sealed class CalendarYearItem(int year, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
{
    public int Year { get; } = year;
    public DayOfWeek FirstDayOfWeek { get; } = firstDayOfWeek;
    public CultureInfo Culture { get; } = culture;
    public DateOnly Today { get; } = today;
}

public sealed class CalendarYearMonthItem(DateOnly firstOfMonth, DayOfWeek firstDayOfWeek, CultureInfo culture, DateOnly today)
{
    public DateOnly FirstOfMonth { get; } = firstOfMonth;
    public DayOfWeek FirstDayOfWeek { get; } = firstDayOfWeek;
    public CultureInfo Culture { get; } = culture;
    public DateOnly Today { get; } = today;
}
