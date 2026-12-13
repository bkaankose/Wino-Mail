#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Wino.Core.Domain;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// Reads a date from palette text: today, tomorrow, yesterday, a weekday ("fri", "next friday"), a day and month in
/// either order ("dec 25", "25 dec") and ISO dates. English and the display language's words both work.
/// </summary>
internal static partial class CommandPaletteDateParser
{
    private static readonly string[] EnglishDays = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
    private static readonly string[] EnglishMonths = ["jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec"];

    /// <param name="query">Text already passed through <see cref="CommandPaletteService.Normalize"/>.</param>
    public static DateTime? Parse(string query, DateTime today)
    {
        var q = query.Trim();
        if (q.Length < 3)
            return null;

        today = today.Date;

        if (IsPrefixOf(q, "today", Translator.CommandPalette_DateToday, 3))
            return today;

        if (IsPrefixOf(q, "tomorrow", Translator.CommandPalette_DateTomorrow, 4))
            return today.AddDays(1);

        if (IsPrefixOf(q, "yesterday", Translator.CommandPalette_DateYesterday, 4))
            return today.AddDays(-1);

        var isNext = false;
        var dayText = q;
        foreach (var next in Words("next", Translator.CommandPalette_DateNext))
        {
            if (q.StartsWith(next + " ", StringComparison.Ordinal))
            {
                isNext = true;
                dayText = q[(next.Length + 1)..].Trim();
                break;
            }
        }

        if (dayText.Length >= 3 && FindWeekday(dayText) is { } weekday)
        {
            var days = ((int)weekday - (int)today.DayOfWeek + 7) % 7;
            if (days == 0)
                days = 7;
            if (isNext && days < 7)
                days += 7;
            return today.AddDays(days);
        }

        if (IsoDate().Match(q) is { Success: true } iso)
            return Create(int.Parse(iso.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(iso.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(iso.Groups[3].Value, CultureInfo.InvariantCulture));

        var dayMonth = DayFirst().Match(q);
        var monthDay = MonthFirst().Match(q);
        string? dayDigits = null, monthText = null;
        if (dayMonth.Success)
        {
            dayDigits = dayMonth.Groups[1].Value;
            monthText = dayMonth.Groups[2].Value;
        }
        else if (monthDay.Success)
        {
            monthText = monthDay.Groups[1].Value;
            dayDigits = monthDay.Groups[2].Value;
        }

        if (dayDigits is null || monthText is null || FindMonth(monthText) is not { } month)
            return null;

        var day = int.Parse(dayDigits, CultureInfo.InvariantCulture);
        var date = Create(today.Year, month, day);
        if (date is { } thisYear && thisYear < today)
            date = Create(today.Year + 1, month, day);
        return date;
    }

    private static DateTime? Create(int year, int month, int day)
        => year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateTime(year, month, day)
            : null;

    private static bool IsPrefixOf(string query, string english, string localized, int minimumLength)
        => query.Length >= minimumLength && Words(english, localized).Any(word => word.StartsWith(query, StringComparison.Ordinal));

    private static IEnumerable<string> Words(string english, string localized)
    {
        yield return english;
        var local = CommandPaletteService.Normalize(localized).Trim();
        if (local.Length > 0 && local != english)
            yield return local;
    }

    private static DayOfWeek? FindWeekday(string text)
    {
        var localDays = CultureInfo.CurrentCulture.DateTimeFormat.DayNames;
        for (var index = 0; index < 7; index++)
        {
            if (EnglishDays[index].StartsWith(text, StringComparison.Ordinal)
                || CommandPaletteService.Normalize(localDays[index]).StartsWith(text, StringComparison.Ordinal))
                return (DayOfWeek)index;
        }

        return null;
    }

    private static int? FindMonth(string text)
    {
        if (text.Length < 3)
            return null;

        var prefix = text[..3];
        var format = CultureInfo.CurrentCulture.DateTimeFormat;
        for (var index = 0; index < 12; index++)
        {
            if (EnglishMonths[index] == prefix
                || CommandPaletteService.Normalize(format.MonthNames[index]).StartsWith(text, StringComparison.Ordinal)
                || CommandPaletteService.Normalize(format.AbbreviatedMonthNames[index]).TrimEnd('.') == text)
                return index + 1;
        }

        return null;
    }

    [GeneratedRegex(@"^(\d{4})-(\d{1,2})-(\d{1,2})$")]
    private static partial Regex IsoDate();

    [GeneratedRegex(@"^(\d{1,2})\.?\s+(\p{L}{3,})\.?$")]
    private static partial Regex DayFirst();

    [GeneratedRegex(@"^(\p{L}{3,})\.?\s+(\d{1,2})$")]
    private static partial Regex MonthFirst();
}
