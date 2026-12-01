using System.Globalization;

namespace Wino.Mail.Controls.Core.Calendar;

/// <summary>
/// Layout and text of the year view (Windows CalendarYearControl): the twelve months of one year as cards in a grid
/// fitted to the available area without scrolling. Each card has the month name, a row of weekday names and six week
/// rows of seven days; only the month's own dates are shown. The cell dates come from <see cref="WinoMiniCalendarGrid"/>.
/// </summary>
public static class WinoCalendarYearGrid
{
    public const int MonthsPerYear = 12;
    public const int Columns = WinoMiniCalendarGrid.Columns;
    public const int Rows = WinoMiniCalendarGrid.Rows;
    public const int CellCount = WinoMiniCalendarGrid.CellCount;

    private static readonly int[] ColumnChoices = [4, 3, 2, 1];

    /// <summary>
    /// The number of card columns (4, 3, 2 or 1) that gives the largest day cell in a <paramref name="width"/> by
    /// <paramref name="height"/> area. A wide area takes 4 x 3, a portrait phone 3 x 4. Ties keep more columns.
    /// </summary>
    public static int ChooseColumns(double width, double height, double spacing, double cardHeaderHeight)
    {
        int best = ColumnChoices[0];
        double bestSize = double.MinValue;
        foreach (int columns in ColumnChoices)
        {
            double size = DaySize(CardSize(width, columns, spacing), CardSize(height, MonthsPerYear / columns, spacing), cardHeaderHeight);
            if (size > bestSize + 0.01)
            {
                best = columns;
                bestSize = size;
            }
        }

        return best;
    }

    /// <summary>The size of one card along an axis with <paramref name="count"/> cards and the spacing between them.</summary>
    public static double CardSize(double length, int count, double spacing)
        => count <= 0 ? 0 : Math.Max(0, (length - (count - 1) * spacing) / count);

    /// <summary>The side of a square day cell in a card; the month name and weekday rows take <paramref name="cardHeaderHeight"/>.</summary>
    public static double DaySize(double cardWidth, double cardHeight, double cardHeaderHeight)
        => Math.Max(0, Math.Min(cardWidth / Columns, (cardHeight - cardHeaderHeight) / Rows));

    /// <summary>The first day of each month of <paramref name="year"/>.</summary>
    public static DateOnly MonthStart(int year, int monthIndex) => new(year, monthIndex + 1, 1);

    /// <summary>The 42 cells of a month card; a cell outside the month is null.</summary>
    public static DateOnly?[] MonthCells(DateOnly firstOfMonth, DayOfWeek firstDayOfWeek)
    {
        var dates = WinoMiniCalendarGrid.GridDates(firstOfMonth, firstDayOfWeek);
        var cells = new DateOnly?[CellCount];
        for (int index = 0; index < CellCount; index++)
        {
            var date = dates[index];
            cells[index] = date.Year == firstOfMonth.Year && date.Month == firstOfMonth.Month ? date : null;
        }

        return cells;
    }

    public static bool IsSameMonth(DateOnly date, DateOnly firstOfMonth) => date.Year == firstOfMonth.Year && date.Month == firstOfMonth.Month;

    /// <summary>The month name at the top of a card.</summary>
    public static string MonthTitle(DateOnly firstOfMonth, CultureInfo culture)
        => culture.TextInfo.ToTitleCase(culture.DateTimeFormat.GetMonthName(firstOfMonth.Month));

    /// <summary>The month button's accessibility text ("December 2026").</summary>
    public static string MonthAccessibilityText(DateOnly firstOfMonth, CultureInfo culture)
        => firstOfMonth.ToString(culture.DateTimeFormat.YearMonthPattern, culture);

    /// <summary>A date button's accessibility text: the long date.</summary>
    public static string DateAccessibilityText(DateOnly date, CultureInfo culture)
        => date.ToString(culture.DateTimeFormat.LongDatePattern, culture);

    public static string DayText(DateOnly date, CultureInfo culture) => date.Day.ToString(culture);

    /// <summary>The shortest weekday name of a column, the first column being <paramref name="firstDayOfWeek"/>.</summary>
    public static string WeekdayName(int column, DayOfWeek firstDayOfWeek, CultureInfo culture)
        => culture.DateTimeFormat.GetShortestDayName((DayOfWeek)WinoMiniCalendarGrid.DayNameIndex(column, firstDayOfWeek));
}
