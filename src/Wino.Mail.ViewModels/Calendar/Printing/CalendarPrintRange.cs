#nullable enable
using System;
using System.Globalization;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;

namespace Wino.Mail.ViewModels.Calendar.Printing;

/// <summary>The days a calendar printout covers: the range choice resolved to dates, its limits and its caption.</summary>
public static class CalendarPrintRange
{
    public const int MaximumAgendaDays = 366;
    public const int MaximumMonths = 12;

    /// <summary>The first and last day (inclusive). The month layout is widened to whole months.</summary>
    public static (DateOnly Start, DateOnly End) Resolve(CalendarPrintOptions options, CalendarPrintRangeContext context)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(context);

        var (start, end) = options.RangeKind switch
        {
            CalendarPrintRangeKind.Today => (context.Today, context.Today),
            CalendarPrintRangeKind.ThisWeek => WeekOf(context.Today, context.FirstDayOfWeek),
            CalendarPrintRangeKind.ThisMonth => MonthOf(context.Today),
            CalendarPrintRangeKind.Custom => (options.From, options.To),
            _ => (context.CurrentViewStart, context.CurrentViewEnd)
        };

        if (options.Layout == CalendarPrintLayout.Month && start <= end)
        {
            start = new DateOnly(start.Year, start.Month, 1);
            end = MonthOf(end).End;
        }

        return (start, end);
    }

    /// <summary>Why the range cannot be printed, or null when it can.</summary>
    public static string? Validate(CalendarPrintLayout layout, DateOnly start, DateOnly end)
    {
        if (end < start)
            return Translator.CalendarPrint_InvalidRange;

        if (layout == CalendarPrintLayout.Month)
        {
            return MonthCount(start, end) > MaximumMonths
                ? string.Format(Translator.CalendarPrint_RangeTooLongMonths, MaximumMonths)
                : null;
        }

        return end.DayNumber - start.DayNumber + 1 > MaximumAgendaDays
            ? string.Format(Translator.CalendarPrint_RangeTooLongDays, MaximumAgendaDays)
            : null;
    }

    /// <summary>"23 – 29 November 2026", "29 November 2026", or "November 2026" for the month layout.</summary>
    public static string Describe(CalendarPrintLayout layout, DateOnly start, DateOnly end, CultureInfo? culture)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        var first = start.ToDateTime(TimeOnly.MinValue);
        var last = end.ToDateTime(TimeOnly.MinValue);

        if (layout == CalendarPrintLayout.Month)
        {
            return start.Year == end.Year && start.Month == end.Month
                ? first.ToString("Y", c)
                : $"{first.ToString("Y", c)} – {last.ToString("Y", c)}";
        }

        var datePattern = DateTimeDisplayFormatter.GetDatePattern(c);
        if (start == end)
            return first.ToString(datePattern, c);

        return start.Year == end.Year
            ? $"{DateTimeDisplayFormatter.FormatMonthDayRange(first, last, c, separator: " – ")} {end.Year.ToString(c)}"
            : $"{first.ToString(datePattern, c)} – {last.ToString(datePattern, c)}";
    }

    public static int MonthCount(DateOnly start, DateOnly end)
        => (end.Year - start.Year) * 12 + end.Month - start.Month + 1;

    private static (DateOnly Start, DateOnly End) WeekOf(DateOnly day, DayOfWeek firstDayOfWeek)
    {
        var offset = ((int)day.DayOfWeek - (int)firstDayOfWeek + 7) % 7;
        var start = day.AddDays(-offset);
        return (start, start.AddDays(6));
    }

    private static (DateOnly Start, DateOnly End) MonthOf(DateOnly day)
    {
        var start = new DateOnly(day.Year, day.Month, 1);
        return (start, start.AddMonths(1).AddDays(-1));
    }
}
