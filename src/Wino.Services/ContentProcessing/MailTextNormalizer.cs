#nullable enable
using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Wino.Services.ContentProcessing;

internal static class MailTextNormalizer
{
    public static string NormalizeHeader(string? value)
    {
        return Normalize(value).Replace('\n', ' ').Trim();
    }

    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }
        StringBuilder stringBuilder = new StringBuilder(value.Length);
        foreach (Rune item in value.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            UnicodeCategory unicodeCategory = Rune.GetUnicodeCategory(item);
            if (((uint)(unicodeCategory - 14) <= 3u || unicodeCategory == UnicodeCategory.OtherNotAssigned) ? true : false)
            {
                int value2 = item.Value;
                if ((value2 == 10 || value2 == 13) ? true : false)
                {
                    stringBuilder.Append('\n');
                }
                else if (item.Value == 9)
                {
                    stringBuilder.Append(' ');
                }
            }
            else
            {
                stringBuilder.Append(item.ToString());
            }
        }
        return Regex.Replace(Regex.Replace(Regex.Replace(stringBuilder.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'), "[\\t\\f\\v \\u00a0]+", " "), " *\\n *", "\n"), "\\n{3,}", "\n\n").Trim();
    }
}
