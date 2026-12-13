using System;
using System.Collections.Generic;
using System.Linq;

namespace Wino.Core.Domain.Models.Settings;

/// <summary>
/// The composer spell-check languages as the preference stores them: one language tag, or several separated by commas
/// ("he-IL,en-US"). The first is the main language; a word is accepted when any of them accepts it. A value saved
/// before several languages could be picked is a single tag and reads as a list of one.
/// </summary>
public static class SpellCheckLanguageCodes
{
    public const char Separator = ',';

    public static string[] Split(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : [.. value.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(IsLanguageTag)
                .Distinct(StringComparer.OrdinalIgnoreCase)];

    public static string Join(IEnumerable<string> codes) => string.Join(Separator, codes);

    // The platforms check languages that need not be app languages, so any well-formed tag is kept (en-GB, pt-PT, sr-Latn-RS).
    public static bool IsLanguageTag(string? value)
        => value is { Length: >= 2 and <= 35 } &&
           char.IsAsciiLetter(value[0]) &&
           char.IsAsciiLetterOrDigit(value[^1]) &&
           value.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');
}
