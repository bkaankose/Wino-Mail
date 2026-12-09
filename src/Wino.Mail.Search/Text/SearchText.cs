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

    /// <summary>A term as an FTS5 string literal, so no character of it is read as query syntax.</summary>
    public static string Quote(string term) => "\"" + term.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
}
