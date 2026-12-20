using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Wino.Mail.Search.Text;

/// <summary>
/// The one text normalization used for indexing and for queries: Turkish dotted and dotless I fold to i, case folds
/// invariantly, diacritics go (ş→s, ö→o, é→e), and a few letters without a decomposition are spelled out (ß→ss,
/// ø→o, ł→l). The SQLite tokenizer then only splits words; it never folds case or removes marks itself.
/// </summary>
public static class SearchText
{
    public static string Normalize(string? text)
        => string.IsNullOrEmpty(text) ? string.Empty : Normalize(text.AsSpan());

    public static string Normalize(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return string.Empty;
        }

        var ascii = true;
        foreach (var c in text)
        {
            if (c > 0x7F)
            {
                ascii = false;
                break;
            }
        }

        if (ascii)
        {
            return string.Create(text.Length, text.ToString(), static (span, source) =>
            {
                for (var i = 0; i < source.Length; i++)
                {
                    var c = source[i];
                    span[i] = c is >= 'A' and <= 'Z' ? (char)(c + 32) : c;
                }
            });
        }

        var folded = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case 'İ' or 'I' or 'ı' or 'i':
                    folded.Append('i');
                    break;
                case 'ß':
                    folded.Append("ss");
                    break;
                case 'Ø' or 'ø':
                    folded.Append('o');
                    break;
                case 'Ł' or 'ł':
                    folded.Append('l');
                    break;
                case 'Đ' or 'đ':
                    folded.Append('d');
                    break;
                case 'Æ' or 'æ':
                    folded.Append("ae");
                    break;
                case 'Œ' or 'œ':
                    folded.Append("oe");
                    break;
                case 'Þ' or 'þ':
                    folded.Append("th");
                    break;
                case '̇':
                    break;
                default:
                    folded.Append(char.ToLowerInvariant(c));
                    break;
            }
        }

        string decomposed;
        try
        {
            decomposed = folded.ToString().Normalize(NormalizationForm.FormD);
        }
        catch (ArgumentException)
        {
            // Lone surrogates cannot be normalized; the folded text is still usable.
            return folded.ToString();
        }

        var result = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            result.Append(c);
        }

        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>The words of normalized text as the index tokenizer (unicode61) splits them: runs of letters and digits.</summary>
    public static List<string> Words(string normalized)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i <= normalized.Length; i++)
        {
            var isWord = i < normalized.Length && IsWordChar(normalized[i]);
            if (isWord && start < 0)
            {
                start = i;
            }
            else if (!isWord && start >= 0)
            {
                words.Add(normalized[start..i]);
                start = -1;
            }
        }

        return words;
    }

    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || char.IsSurrogate(c);

    // A word written in one of these scripts may start with short words joined to it (Hebrew ו, ה, ב, כ, ל, מ, ש), and
    // the index matches a term only at the start of a word. One row per script; a language is added as a row here.
    private sealed record JoinedPrefixRule(char FirstLetter, char LastLetter, string[] Prefixes, int MaxPrefixes, int MinRemainingLength)
    {
        public bool Contains(char c) => c >= FirstLetter && c <= LastLetter;
    }

    private static readonly JoinedPrefixRule[] JoinedPrefixRules =
    [
        new('\u05D0', '\u05EA', ["ו", "ה", "ב", "כ", "ל", "מ", "ש"], MaxPrefixes: 3, MinRemainingLength: 3),
    ];

    /// <summary>
    /// For indexing only: the normalized text followed by each run of a <see cref="JoinedPrefixRules"/> script's letters
    /// with one or more joined prefixes removed, so a search for משלוח also finds למשלוח and והמשלוח. A run ends at any
    /// other character, such as an emoji written next to the word. Queries are not expanded.
    /// </summary>
    public static string WithPrefixFreeForms(string normalized)
    {
        if (string.IsNullOrEmpty(normalized))
        {
            return normalized;
        }

        HashSet<string>? forms = null;
        foreach (var rule in JoinedPrefixRules)
        {
            var i = 0;
            while (i < normalized.Length)
            {
                if (!rule.Contains(normalized[i]))
                {
                    i++;
                    continue;
                }

                var start = i;
                while (i < normalized.Length && rule.Contains(normalized[i]))
                {
                    i++;
                }

                var rest = normalized[start..i];
                for (var removed = 0; removed < rule.MaxPrefixes; removed++)
                {
                    var prefix = MatchingPrefix(rest, rule.Prefixes);
                    if (prefix is null || rest.Length - prefix.Length < rule.MinRemainingLength)
                    {
                        break;
                    }

                    rest = rest[prefix.Length..];
                    (forms ??= new HashSet<string>(StringComparer.Ordinal)).Add(rest);
                }
            }
        }

        return forms is null ? normalized : normalized + FormSeparator + string.Join(FormSeparator, forms);
    }

    // The tokenizer keeps a private-use character as a word, and no query produces one, so a separator word between the
    // forms (and after the text) keeps a phrase from matching across them.
    private const string FormSeparator = " \uE000 ";

    private static string? MatchingPrefix(string word, string[] prefixes)
    {
        string? longest = null;
        foreach (var prefix in prefixes)
        {
            if (word.StartsWith(prefix, StringComparison.Ordinal) && (longest is null || prefix.Length > longest.Length))
            {
                longest = prefix;
            }
        }

        return longest;
    }

    /// <summary>A term as an FTS5 string literal, so no character of it is read as query syntax.</summary>
    public static string Quote(string term) => "\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
