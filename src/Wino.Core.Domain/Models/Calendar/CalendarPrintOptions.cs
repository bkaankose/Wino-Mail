#nullable enable
using System;

namespace Wino.Core.Domain.Models.Calendar;

public enum CalendarPrintLayout
{
    Agenda,
    Month
}

public enum CalendarPrintRangeKind
{
    CurrentView,
    Today,
    ThisWeek,
    ThisMonth,
    Custom
}

public enum CalendarPrintAction
{
    Print,
    SaveAsPdf
}

/// <summary>What the Print calendar dialog asks for. <see cref="From"/> and <see cref="To"/> are used for a custom range.</summary>
public sealed record CalendarPrintOptions(
    CalendarPrintLayout Layout,
    CalendarPrintRangeKind RangeKind,
    DateOnly From,
    DateOnly To,
    bool IncludeLocation,
    bool IncludeDescription,
    bool IncludeDeclined,
    bool PrintInColor);

/// <summary>The days the calendar shows now and the week settings the range choices are resolved with.</summary>
public sealed record CalendarPrintRangeContext(DateOnly Today, DateOnly CurrentViewStart, DateOnly CurrentViewEnd, DayOfWeek FirstDayOfWeek);

public sealed record CalendarPrintDialogResult(CalendarPrintOptions Options, CalendarPrintAction Action);
