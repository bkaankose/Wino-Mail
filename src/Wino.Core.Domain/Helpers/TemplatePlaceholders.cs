#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Wino.Core.Domain.Helpers;

/// <summary>What the placeholders of an email template stand for in one message.</summary>
public sealed record TemplatePlaceholderValues
{
    public string? AccountName { get; init; }
    public string? AccountAddress { get; init; }
    public string? SenderName { get; init; }

    /// <summary>The names, or else the addresses, of the people in To.</summary>
    public IReadOnlyList<string> Recipients { get; init; } = Array.Empty<string>();
    public string? Subject { get; init; }
    public required DateTime Now { get; init; }
    public required CultureInfo Culture { get; init; }
}

/// <summary>
/// The placeholders of an email template: <c>{{ name }}</c>, or <c>{{ date("dd/MM/yyyy") }}</c> with a date format. Only
/// the names below exist and nothing is evaluated, because a template can come from someone else.
/// </summary>
public static class TemplatePlaceholders
{
    public const string Open = "{{";
    public const string Close = "}}";

    private const int MaximumFormatLength = 40;
    private const int MaximumShownLength = 60;
    private const string QuoteCharacters = "\"'“”„‟‘’‚‛";
    private const string StandardFormats = "dDfFgGmMtTyY";
    private const string FormatLetters = "dMyhHmst";
    private const string FormatSeparators = " .,-/:";

    private const string AccountName = "accountName";
    private const string AccountAddress = "accountAddress";
    private const string SenderName = "senderName";
    private const string Recipients = "recipients";
    private const string Subject = "subject";
    private const string Date = "date";
    private const string WeekStart = "weekStart";
    private const string WeekEnd = "weekEnd";

    /// <summary>The placeholders to choose from, as they are written in the template body.</summary>
    public static IReadOnlyList<string> ForBody { get; } = Write(AccountName, AccountAddress, SenderName, Recipients, Subject, Date, Date + "(\"dd/MM/yyyy\")", WeekStart, WeekEnd);

    /// <summary>The same for the template subject, which cannot contain the message subject.</summary>
    public static IReadOnlyList<string> ForSubject { get; } = Write(AccountName, AccountAddress, SenderName, Recipients, Date, Date + "(\"dd/MM/yyyy\")", WeekStart, WeekEnd);

    /// <summary>True for a known placeholder with a usable format. <paramref name="placeholder"/> includes the braces.</summary>
    public static bool IsValid(string placeholder, bool isSubject) => TryParse(placeholder, isSubject, out _, out _);

    /// <summary>The text for a placeholder, on one line; null when it is not valid or has no value in this message.</summary>
    public static string? Resolve(string placeholder, TemplatePlaceholderValues values, bool isSubject)
    {
        ArgumentNullException.ThrowIfNull(values);

        if (!TryParse(placeholder, isSubject, out var name, out var format)) return null;

        var value = name switch
        {
            AccountName => values.AccountName,
            AccountAddress => values.AccountAddress,
            SenderName => values.SenderName,
            Recipients => string.Join(", ", values.Recipients.Where(static recipient => !string.IsNullOrWhiteSpace(recipient))),
            Subject => values.Subject,
            Date => FormatDate(values.Now, format, values.Culture),
            WeekStart => FormatDate(GetWeekStart(values), format, values.Culture),
            _ => FormatDate(GetWeekStart(values).AddDays(6), format, values.Culture)
        };

        value = value?.ReplaceLineEndings(" ").Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    /// <summary>Resolves the placeholders of a subject once; one that fails keeps its text.</summary>
    public static string ResolveSubject(string? subject, TemplatePlaceholderValues values)
    {
        if (string.IsNullOrEmpty(subject)) return string.Empty;

        var result = new StringBuilder(subject.Length);
        var end = 0;
        foreach (var (start, length, isClosed) in Scan(subject))
        {
            result.Append(subject, end, start - end);
            var placeholder = subject.Substring(start, length);
            result.Append((isClosed ? Resolve(placeholder, values, true) : null) ?? placeholder);
            end = start + length;
        }

        return result.Append(subject, end, subject.Length - end).ToString();
    }

    /// <summary>Everything in the subject that starts as a placeholder does.</summary>
    public static IReadOnlyList<string> FindInSubject(string? subject)
        => string.IsNullOrEmpty(subject)
            ? Array.Empty<string>()
            : Scan(subject).Select(match => subject.Substring(match.Start, match.Length)).ToArray();

    /// <summary>The start of a long text, for a message that names it. An unclosed placeholder runs to the end of its line.</summary>
    public static string Shorten(string placeholder)
        => placeholder.Length <= MaximumShownLength ? placeholder : string.Concat(placeholder.AsSpan(0, MaximumShownLength).TrimEnd(), "…");

    private static string[] Write(params string[] names) => names.Select(static name => $"{Open} {name} {Close}").ToArray();

    private static IEnumerable<(int Start, int Length, bool IsClosed)> Scan(string text)
    {
        var position = 0;
        while (text.IndexOf(Open, position, StringComparison.Ordinal) is var start and >= 0)
        {
            var close = text.IndexOf(Close, start + Open.Length, StringComparison.Ordinal);
            if (close < 0)
            {
                yield return (start, text.Length - start, false);
                yield break;
            }

            position = close + Close.Length;
            yield return (start, position - start, true);
        }
    }

    private static bool TryParse(string placeholder, bool isSubject, out string name, out string? format)
    {
        name = string.Empty;
        format = null;

        if (placeholder is null || !placeholder.StartsWith(Open, StringComparison.Ordinal) || !placeholder.EndsWith(Close, StringComparison.Ordinal)
            || placeholder.Length < Open.Length + Close.Length)
        {
            return false;
        }

        // An editor puts zero width spaces into text; Trim takes the no-break ones.
        var content = placeholder[Open.Length..^Close.Length].Replace("\u200B", string.Empty).Trim();
        var parenthesis = content.IndexOf('(');
        var written = (parenthesis < 0 ? content : content[..parenthesis]).TrimEnd();

        if (Known(written) is not { } known || (isSubject && known == Subject)) return false;

        name = known;
        if (parenthesis < 0) return true;
        if (known is not (Date or WeekStart or WeekEnd) || !content.EndsWith(')')) return false;

        var argument = content[(parenthesis + 1)..^1].Trim();
        if (argument.Length == 0) return true;
        if (argument.Length < 3 || !QuoteCharacters.Contains(argument[0]) || !QuoteCharacters.Contains(argument[^1])) return false;

        format = argument[1..^1].Replace('\u00A0', ' ');
        return IsDateFormat(format);
    }

    private static string? Known(string name)
    {
        foreach (var known in (ReadOnlySpan<string>)[AccountName, AccountAddress, SenderName, Recipients, Subject, Date, WeekStart, WeekEnd])
        {
            if (known.Equals(name, StringComparison.OrdinalIgnoreCase)) return known;
        }

        return null;
    }

    private static bool IsDateFormat(string format)
    {
        if (format.Length > MaximumFormatLength) return false;
        if (format.Length == 1) return StandardFormats.Contains(format[0]);

        // A percent sign makes a single letter a custom format: %d is the day of the month.
        var letters = format[0] == '%' ? format[1..] : format;
        return letters.Any(FormatLetters.Contains) && letters.All(static c => FormatLetters.Contains(c) || FormatSeparators.Contains(c));
    }

    private static string? FormatDate(DateTime date, string? format, CultureInfo culture)
    {
        try
        {
            return date.ToString(format ?? "d", culture);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static DateTime GetWeekStart(TemplatePlaceholderValues values)
    {
        var days = ((int)values.Now.DayOfWeek - (int)values.Culture.DateTimeFormat.FirstDayOfWeek + 7) % 7;
        return values.Now.Date.AddDays(-days);
    }
}
