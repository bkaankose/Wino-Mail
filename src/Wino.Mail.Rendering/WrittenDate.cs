using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Wino.Mail.Rendering;

/// <summary>
/// Reads a date and time that a mail client wrote as text in one of the app's languages. Null for anything that can
/// mean more than one moment: no year or time, "03/04/2026", a named time zone, or languages that disagree.
/// </summary>
internal static partial class WrittenDate
{
    private const int MinYear = 1970;
    private const int MaxYear = 2100;
    private const int MinMonthPrefix = 3;

    // Words that follow a time without changing it. Any other word there may be a part of the day ("3:04 nachm.").
    private static readonly HashSet<string> WordsAfterTime = new(StringComparer.OrdinalIgnoreCase)
    {
        "uhr", "h", "schrieb", "schreef", "skrev", "wrote", "написа", "kirjoitti", "odesílatel", "používateľ", "tarihinde", "写道", "寫道"
    };

    private static readonly Lazy<Names[]> Languages = new(static () => CreateNames().ToArray());

    [GeneratedRegex(@"(?<![\d.:+−]|(?:UTC|GMT|\d ?)-)(?<h>\d{1,2})(?::(?<m>\d{2})(?::(?<s>\d{2}))?|\.(?<m>\d{2})(?:\.(?<s>\d{2}))?)(?![\d:]|\.\s?\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Time();

    [GeneratedRegex(@"\G\s*\(?(?:(?<utc>GMT|UTC|Z)(?![\p{L}])\s*)?(?:(?<sign>[+\-−])(?<h>\d{1,2}):?(?<m>\d{2})?(?!\d))?\)?", RegexOptions.CultureInvariant)]
    private static partial Regex Offset();

    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})\s?[年년]\s?(?<mo>\d{1,2})\s?[月월]\s?(?<d>\d{1,2})\s?[日일]", RegexOptions.CultureInvariant)]
    private static partial Regex EastAsianDate();

    [GeneratedRegex(@"(?<!\d)(?<y>\d{4})(?<sep>[-/.])\s?(?<mo>\d{1,2})\k<sep>\s?(?<d>\d{1,2})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearFirstDate();

    [GeneratedRegex(@"(?<!\d)(?<a>\d{1,2})(?<sep>[-/.])\s?(?<b>\d{1,2})\k<sep>\s?(?<y>\d{4})(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearLastDate();

    [GeneratedRegex(@"(?<!\p{L})(?:tháng|thg)\s?(?<mo>\d{1,2})(?!\d)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex VietnameseMonth();

    [GeneratedRegex(@"\d+|[\p{L}\p{M}]+", RegexOptions.CultureInvariant)]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<![\p{L}\d])(?!(?:AM|PM|GMT|UTC)(?!\p{L}))[A-Z]{2,5}(?![\p{L}\d])", RegexOptions.CultureInvariant)]
    private static partial Regex Capitals();

    /// <summary>The written moment: UTC when the text names an offset, otherwise the clock time as written.</summary>
    public static DateTime? Read(string text)
    {
        text = text.Replace('\u202F', ' ').Replace('\u00A0', ' ').Replace("\u200E", string.Empty).Replace("\u200F", string.Empty).Trim();

        if (FindTime(text) is not { } time)
            return null;

        var readings = new List<(DateTime Value, bool? FitsWeekday)>();

        foreach (var names in Languages.Value)
        {
            if (Read(text, time, names) is { } reading)
                readings.Add(reading);
        }

        // "so" is a Czech Saturday and a German Sunday: a language whose weekday fits the date outranks the others.
        if (readings.Any(static reading => reading.FitsWeekday == true))
            readings.RemoveAll(static reading => reading.FitsWeekday != true);
        else if (readings.Any(static reading => reading.FitsWeekday == false))
            return null;

        return readings.Count > 0 && readings.All(reading => reading.Value == readings[0].Value && reading.Value.Kind == readings[0].Value.Kind)
            ? readings[0].Value
            : null;
    }

    // "5.12.2026 15.04" holds two dotted groups, so a time with a colon is preferred and a dotted one must be the only one.
    private static Match? FindTime(string text)
    {
        var dates = YearLastDate().Matches(text).Concat(YearFirstDate().Matches(text)).ToArray();
        var times = Time().Matches(text).Where(time => !dates.Any(date => time.Index < date.Index + date.Length && date.Index < time.Index + time.Length)).ToArray();
        var colons = times.Where(static time => time.Value.Contains(':')).ToArray();

        return colons.Length == 1 ? colons[0] : colons.Length == 0 && times.Length == 1 ? times[0] : null;
    }

    private static (DateTime Value, bool? FitsWeekday)? Read(string text, Match time, Names names)
    {
        var hour = Number(time, "h");
        var minute = Number(time, "m");
        var second = time.Groups["s"].Success ? Number(time, "s") : 0;

        if (hour > 23 || minute > 59 || second > 59)
            return null;

        var start = time.Index;
        var end = time.Index + time.Length;

        if (ReadHalfDay(text, ref start, ref end, names) is { } isAfternoon)
        {
            if (hour is 0 or > 12)
                return null;

            hour = hour % 12 + (isAfternoon ? 12 : 0);
        }
        else if (hour is > 0 and <= 12 && HasUnknownNeighbour(text, start, end, names))
        {
            return null;
        }

        TimeSpan? offset = null;
        var zone = Offset().Match(text, end);

        if (zone.Groups["utc"].Success || zone.Groups["sign"].Success)
        {
            var minutes = zone.Groups["sign"].Success
                ? Number(zone, "h") * 60 + (zone.Groups["m"].Success ? Number(zone, "m") : 0)
                : 0;

            if (minutes > 14 * 60)
                return null;

            offset = TimeSpan.FromMinutes(zone.Groups["sign"].Value is "" or "+" ? minutes : -minutes);
            end = zone.Index + zone.Length;
        }

        var rest = string.Concat(text.AsSpan(0, start), " ", text.AsSpan(end));

        // "EST", "MEZ": a zone whose offset the text does not give.
        if (Capitals().Matches(rest).Any(match => !names.IsKnown(match.Value)))
            return null;

        if (ReadDay(ref rest, names) is not { } day)
            return null;

        var value = day.AddHours(hour).AddMinutes(minute).AddSeconds(second);

        return (offset is { } difference ? DateTime.SpecifyKind(value - difference, DateTimeKind.Utc) : value, FitsWeekday(day, rest, names));
    }

    private static bool? ReadHalfDay(string text, ref int start, ref int end, Names names)
    {
        foreach (var (written, isAfternoon) in names.HalfDays)
        {
            var after = end;
            while (after < text.Length && text[after] == ' ') after++;

            if (string.Compare(text, after, written, 0, written.Length, StringComparison.OrdinalIgnoreCase) == 0
                && (after + written.Length == text.Length || !char.IsLetter(text[after + written.Length])))
            {
                end = after + written.Length;
                return isAfternoon;
            }

            // Only languages with their own script or letters put it before the time; "am" there is a German word.
            if (Ascii.IsValid(written))
                continue;

            var before = start;
            while (before > 0 && text[before - 1] == ' ') before--;

            if (before >= written.Length
                && string.Compare(text, before - written.Length, written, 0, written.Length, StringComparison.OrdinalIgnoreCase) == 0
                && (before == written.Length || IsEastAsian(written[0]) || !char.IsLetter(text[before - written.Length - 1])))
            {
                start = before - written.Length;
                return isAfternoon;
            }
        }

        return null;
    }

    private static bool HasUnknownNeighbour(string text, int start, int end, Names names)
    {
        while (end < text.Length && text[end] == ' ') end++;

        var next = end;
        while (next < text.Length && char.IsLetter(text[next])) next++;

        if (next > end)
        {
            var word = text[end..next];

            if (word is not ("GMT" or "UTC" or "Z") && !WordsAfterTime.Contains(word) && !names.IsKnown(word))
                return true;
        }

        // "晚上8:04" and "PM 3:04": a part of the day before the time.
        var before = text[..start].TrimEnd();

        return before.Length > 0
            && (before.EndsWith("AM", StringComparison.Ordinal) || before.EndsWith("PM", StringComparison.Ordinal)
                || IsEastAsian(before[^1]) && !names.IsKnown(before[^1..]) && !"日일".Contains(before[^1]));
    }

    // Takes the date's own characters out of the text: the "月" of a date is also a Japanese Monday.
    private static DateTime? ReadDay(ref string text, Names names)
    {
        foreach (var dates in new[] { EastAsianDate(), YearFirstDate() })
        {
            if (!Single(dates.Matches(text), out var date))
                continue;

            text = Without(text, date);
            return Checked(Number(date, "y"), Number(date, "mo"), Number(date, "d"));
        }

        if (!Single(YearLastDate().Matches(text), out var yearLast))
            return ReadNamedMonth(text, names);

        text = Without(text, yearLast);
        return ReadYearLast(yearLast, text, names);
    }

    // Dots are written day first everywhere. With "/" or "-" the order is known only from a day above 12, equal
    // numbers, or a weekday that fits one order.
    private static DateTime? ReadYearLast(Match match, string rest, Names names)
    {
        var (first, second, year) = (Number(match, "a"), Number(match, "b"), Number(match, "y"));
        var dayFirst = Checked(year, second, first);

        if (match.Groups["sep"].Value == ".")
            return dayFirst;

        var monthFirst = Checked(year, first, second);

        if (dayFirst is not { } day || monthFirst is not { } month || day == month)
            return dayFirst ?? monthFirst;

        return (FitsWeekday(day, rest, names), FitsWeekday(month, rest, names)) switch
        {
            (true, false) => day,
            (false, true) => month,
            _ => null
        };
    }

    private static DateTime? ReadNamedMonth(string text, Names names)
    {
        if (names.IsVietnamese && Single(VietnameseMonth().Matches(text), out var vietnamese))
            return ReadDayAndYear(Without(text, vietnamese), Number(vietnamese, "mo"));

        DateTime? found = null;
        var words = Token().Matches(text).Where(static token => char.IsLetter(token.Value[0])).ToArray();
        var months = words.Select(word => names.GetMonth(word.Value)).ToArray();

        for (var i = 0; i < words.Length; i++)
        {
            if (months[i] is not { } month)
                continue;

            // "mar, 3 mar 2026": a short weekday can be written as a month.
            var isOnlyMonth = true;

            for (var j = 0; j < words.Length && isOnlyMonth; j++)
                isOnlyMonth = j == i || months[j] is null || names.IsWeekday(words[j].Value);

            if (!isOnlyMonth || ReadDayAndYear(Without(text, words[i]), month) is not { } value)
                continue;

            if (found is { } other && other != value)
                return null;

            found = value;
        }

        return found;
    }

    private static DateTime? ReadDayAndYear(string text, int month)
    {
        var numbers = Token().Matches(text).Where(static token => char.IsDigit(token.Value[0])).ToArray();

        if (numbers.Length != 2)
            return null;

        var year = numbers.SingleOrDefault(static number => number.Length == 4);
        var day = numbers.SingleOrDefault(static number => number.Length <= 2);

        return year is null || day is null ? null : Checked(Number(year), month, Number(day));
    }

    private static DateTime? Checked(int year, int month, int day)
        => year is >= MinYear and <= MaxYear && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateTime(year, month, day)
            : null;

    /// <summary>Whether the text names the date's weekday; null when it names none.</summary>
    private static bool? FitsWeekday(DateTime date, string text, Names names)
    {
        bool? fits = null;

        foreach (Match token in Token().Matches(text))
        {
            if (names.IsWeekday(token.Value, date.DayOfWeek))
                return true;

            if (names.IsWeekday(token.Value))
                fits = false;
        }

        return fits;
    }

    private static bool Single(MatchCollection matches, out Match match)
    {
        match = matches.Count == 1 ? matches[0] : Match.Empty;
        return matches.Count == 1;
    }

    private static string Without(string text, Capture match)
        => string.Concat(text.AsSpan(0, match.Index), " ", text.AsSpan(match.Index + match.Length));

    private static int Number(Match match, string group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);

    private static int Number(Capture capture) => int.Parse(capture.ValueSpan, CultureInfo.InvariantCulture);

    private static bool IsEastAsian(char character) => character is >= '\u2E80' and <= '\uD7FF';

    private static IEnumerable<Names> CreateNames()
    {
        foreach (var language in Wino.Services.TranslationService.CreateAvailableLanguages())
        {
            CultureInfo culture;

            try
            {
                culture = CultureInfo.GetCultureInfo(language.Code);
            }
            catch (CultureNotFoundException)
            {
                continue;
            }

            yield return new Names(culture);
        }
    }

    /// <summary>The month, weekday and AM/PM names of one language, compared without case and dots.</summary>
    private sealed class Names
    {
        private readonly Dictionary<string, int> _months = new(StringComparer.Ordinal);
        private readonly HashSet<string> _exact = new(StringComparer.Ordinal);
        private readonly HashSet<string> _ambiguousMonths = new(StringComparer.Ordinal);
        private readonly string[][] _weekdays = new string[7][];

        public Names(CultureInfo culture)
        {
            var format = culture.DateTimeFormat;
            IsVietnamese = culture.TwoLetterISOLanguageName == "vi";

            for (var month = 0; month < 12; month++)
            {
                AddMonth(format.MonthNames[month], month + 1);
                AddMonth(format.MonthGenitiveNames[month], month + 1);
                AddMonth(format.AbbreviatedMonthNames[month], month + 1);
                AddMonth(format.AbbreviatedMonthGenitiveNames[month], month + 1);
            }

            // Clients cut month names at different lengths ("Sept", "jouluk"), so every unique beginning counts too.
            foreach (var (name, month) in _months.ToArray())
            {
                for (var length = MinMonthPrefix; length < name.Length; length++)
                {
                    var prefix = name[..length];

                    if (_ambiguousMonths.Contains(prefix))
                        continue;

                    if (_months.TryGetValue(prefix, out var other) && other != month)
                    {
                        if (!_exact.Contains(prefix))
                        {
                            _months.Remove(prefix);
                            _ambiguousMonths.Add(prefix);
                        }
                    }
                    else
                    {
                        _months[prefix] = month;
                    }
                }
            }

            for (var day = 0; day < 7; day++)
            {
                var names = new List<string> { format.DayNames[day], format.AbbreviatedDayNames[day] };

                // Windows and ICU data and the clients disagree on the short Chinese form.
                if (culture.TwoLetterISOLanguageName == "zh")
                    names.AddRange(new[] { "周", "週", "星期" }.Select(prefix => prefix + "日一二三四五六"[day]));

                _weekdays[day] = names.Select(Normalize).Where(static name => name.Length > 0).Distinct().ToArray();
            }

            HalfDays = CreateHalfDays(format);
        }

        public bool IsVietnamese { get; }
        public (string Text, bool IsAfternoon)[] HalfDays { get; }

        // Hebrew writes "in" as a letter in front of the month name.
        public int? GetMonth(string word)
            => _months.TryGetValue(Normalize(word), out var month) || word.StartsWith('ב') && _months.TryGetValue(Normalize(word[1..]), out month) ? month : null;

        public bool IsWeekday(string word) => _weekdays.Any(names => names.Contains(Normalize(word)));

        public bool IsWeekday(string word, DayOfWeek day) => _weekdays[(int)day].Contains(Normalize(word));

        public bool IsKnown(string word) => GetMonth(word) is not null || IsWeekday(word);

        private void AddMonth(string name, int month)
        {
            name = Normalize(name);

            // Japanese, Korean and Vietnamese month "names" are numbers, which their own patterns read.
            if (name.Length == 0 || name.Any(static character => char.IsDigit(character)) || name.Contains(' '))
                return;

            _months[name] = month;
            _exact.Add(name);
        }

        private static (string, bool)[] CreateHalfDays(DateTimeFormatInfo format)
        {
            var halfDays = new List<(string Text, bool IsAfternoon)> { ("AM", false), ("PM", true), ("a.m.", false), ("p.m.", true), ("a. m.", false), ("p. m.", true) };

            if (format.AMDesignator.Length > 0 && format.PMDesignator.Length > 0
                && !string.Equals(format.AMDesignator, format.PMDesignator, StringComparison.OrdinalIgnoreCase))
            {
                halfDays.Add((format.AMDesignator.Replace('\u00A0', ' ').Replace('\u202F', ' '), false));
                halfDays.Add((format.PMDesignator.Replace('\u00A0', ' ').Replace('\u202F', ' '), true));
            }

            return halfDays.OrderByDescending(static halfDay => halfDay.Text.Length).ToArray();
        }

        private static string Normalize(string word) => word.Replace(".", string.Empty).Replace("׳", string.Empty).Trim().ToLowerInvariant();
    }
}
