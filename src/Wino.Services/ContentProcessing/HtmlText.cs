#nullable enable
using System;
using System.Text;

namespace Wino.Services.ContentProcessing;

/// <summary>
/// HTML encoding for text written back into a mail. <c>HtmlEntity.Entitize</c> was used before; it leaves <c>&lt;</c>,
/// <c>&gt;</c> and <c>&amp;</c> raw (so visible text such as <c>&lt;address&gt;</c> or <c>&amp;lt;img&amp;gt;</c> became
/// markup) and writes each UTF-16 half of an emoji as its own entity, which browsers show as two U+FFFD. Only the
/// characters that are markup are escaped here; everything else, emoji included, is written as itself.
/// </summary>
internal static class HtmlText
{
    /// <summary>Text content: <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c>.</summary>
    public static string Encode(string text) => Escape(text, quote: false);

    /// <summary>A decoded value placed inside a double-quoted attribute: the text escapes plus <c>"</c>.</summary>
    public static string EncodeAttribute(string value) => Escape(value, quote: true);

    /// <summary>
    /// An attribute value as HtmlAgilityPack returns it, still in its source (encoded) form, placed inside double
    /// quotes. Only <c>"</c> is escaped: escaping <c>&amp;</c> again would turn <c>a=1&amp;amp;b=2</c> into
    /// <c>a=1&amp;amp;amp;b=2</c>.
    /// </summary>
    public static string QuoteRawAttribute(string rawValue) => rawValue.Replace("\"", "&quot;", StringComparison.Ordinal);

    private static string Escape(string text, bool quote)
    {
        if (text.AsSpan().IndexOfAny(quote ? "&<>\"" : "&<>") < 0)
        {
            return text;
        }

        var builder = new StringBuilder(text.Length + 16);
        foreach (var character in text)
        {
            switch (character)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '<':
                    builder.Append("&lt;");
                    break;
                case '>':
                    builder.Append("&gt;");
                    break;
                case '"' when quote:
                    builder.Append("&quot;");
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString();
    }
}
