#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace Wino.Core.Domain.Helpers;

/// <summary>Turns a phone number as people write it into a tel: address.</summary>
public static partial class PhoneNumberUri
{
    // "+31 (0)6 …": the bracketed zero is only dialled inside the country, never after the country code.
    [GeneratedRegex(@"\(\s*0\s*\)", RegexOptions.CultureInvariant)]
    private static partial Regex TrunkPrefix();

    // Digits of an extension must not run on into the number, which would call somebody else.
    [GeneratedRegex(@"\s*(?:[,;]+\s*(?:ext=)?|ext\.?|x)\s*\d+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Extension();

    public static Uri? Create(string? number)
    {
        var text = number?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;

        text = Extension().Replace(text, string.Empty);
        if (text.StartsWith('+'))
            text = TrunkPrefix().Replace(text, string.Empty);

        // A number spelled with letters cannot be reduced to its digits, so the calling app gets it as written.
        var target = text.Any(char.IsLetter)
            ? text
            : new string(text.Where((character, index) => char.IsAsciiDigit(character) || character is '*' or '#' || (character == '+' && index == 0)).ToArray());

        return target.Any(char.IsAsciiDigit) && Uri.TryCreate($"tel:{Uri.EscapeDataString(target).Replace("%2B", "+", StringComparison.Ordinal)}", UriKind.Absolute, out var uri)
            ? uri
            : null;
    }
}
