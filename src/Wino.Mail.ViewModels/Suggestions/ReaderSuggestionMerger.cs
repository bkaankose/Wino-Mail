#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// Builds the one list of suggestions the reader card shows: Wino Intelligence first, then the verified device code,
/// then the on-device chips in their own order. A fact found twice is shown once and the first source wins, so Wino
/// Intelligence beats the device and a one-time code beats the same digits read as a tracking number. Facts are
/// compared by their typed value, never by their labels.
/// </summary>
public static class ReaderSuggestionMerger
{
    public static List<MailSuggestionViewModel> Merge(params IEnumerable<MailSuggestionViewModel>[] sourcesInOrder)
    {
        ArgumentNullException.ThrowIfNull(sourcesInOrder);

        var merged = new List<MailSuggestionViewModel>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var source in sourcesInOrder)
        {
            foreach (var suggestion in source)
            {
                if (seen.Add(ValueKey(suggestion)))
                    merged.Add(suggestion);
            }
        }

        return merged;
    }

    /// <summary>The chip for a one-time code the device verified before the reader opened the message.</summary>
    public static MailSuggestionViewModel CreateCodeSuggestion(string code, MailSuggestionSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);

        return new MailSuggestionViewModel(
            MailSuggestionKind.VerificationCode,
            $"code|{code}",
            WinoIconGlyph.Key,
            Translator.MailSuggestion_Kind_Code,
            code,
            [new MailSuggestionAction(MailSuggestionActionKind.Copy, Translator.MailSuggestion_CopyCode, WinoIconGlyph.Copy)])
        {
            CopyText = code,
            Source = source
        };
    }

    /// <summary>A value two suggestions share when they are the same fact.</summary>
    public static string ValueKey(MailSuggestionViewModel suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);

        if (!string.IsNullOrWhiteSpace(suggestion.CopyText))
            return $"copy|{NormalizeCode(suggestion.CopyText)}";

        if (suggestion.Start != default)
            return $"when|{suggestion.Start.Ticks}|{suggestion.End.Ticks}|{suggestion.IsAllDay}";

        return $"key|{suggestion.Key}";
    }

    public static string NormalizeCode(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsWhiteSpace(character) || character is '-' or '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014')
                continue;

            builder.Append(char.ToUpperInvariant(character));
        }

        return builder.ToString();
    }
}
