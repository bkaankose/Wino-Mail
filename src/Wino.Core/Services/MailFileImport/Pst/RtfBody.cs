#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using MimeKit.Tnef;

namespace Wino.Core.Services.MailFileImport.Pst;

/// <summary>
/// The body of a message that Outlook stored only as compressed RTF (MS-OXRTFCP). RTF that Outlook made from HTML or
/// from plain text carries the original (MS-OXRTFEX), which is returned as it was; other RTF gives its plain text.
/// </summary>
internal static class RtfBody
{
    private sealed class Group
    {
        public int UnicodeSkip = 1;
        public bool IsIgnored;
        public bool IsRtfOnly;
        public bool IsHtmlTag;
        public Encoding? FontEncoding;

        public Group Clone() => (Group)MemberwiseClone();
    }

    public static (string? Html, string? Text) Read(byte[] compressed)
    {
        if (compressed.Length <= 16)
            return default;

        using var decompressed = new MemoryStream();
        var filter = new RtfCompressedToRtf();
        var output = filter.Flush(compressed, 0, compressed.Length, out var start, out var length);
        decompressed.Write(output, start, length);

        return Parse(decompressed.ToArray());
    }

    private static (string? Html, string? Text) Parse(byte[] rtf)
    {
        var isHtml = IndexOf(rtf, "\\fromhtml1"u8) >= 0;
        var result = new StringBuilder();
        var pending = new List<byte>();
        var groups = new Stack<Group>();
        var group = new Group();
        var encoding = PstText.DefaultEncoding;
        var fonts = new Dictionary<int, Encoding?>();
        var fontTableDepth = -1;
        var currentFont = 0;
        var skip = 0;
        var isStarred = false;

        // HTML text is outside \htmlrtf groups and inside \*\htmltag; everything else of the RTF is a copy for RTF readers.
        bool IsVisible() => !group.IsIgnored && !group.IsRtfOnly && fontTableDepth < 0;

        void Flush()
        {
            if (pending.Count == 0)
                return;

            result.Append((group.IsHtmlTag ? encoding : group.FontEncoding ?? encoding).GetString(pending.ToArray()));
            pending.Clear();
        }

        void AppendByte(byte value)
        {
            if (skip > 0)
                skip--;
            else if (IsVisible())
                pending.Add(value);
        }

        void AppendText(string text)
        {
            if (!IsVisible())
                return;

            Flush();
            result.Append(text);
        }

        for (var i = 0; i < rtf.Length; i++)
        {
            var current = rtf[i];

            switch (current)
            {
                case (byte)'{':
                    Flush();
                    groups.Push(group);
                    group = group.Clone();
                    skip = 0;
                    isStarred = false;
                    continue;

                case (byte)'}':
                    Flush();
                    if (groups.Count == 0)
                        break;
                    group = groups.Pop();
                    skip = 0;
                    if (groups.Count < fontTableDepth)
                        fontTableDepth = -1;
                    continue;

                case (byte)'\r':
                case (byte)'\n':
                case 0:
                    continue;

                case not (byte)'\\':
                    AppendByte(current);
                    continue;
            }

            if (current == (byte)'}' || ++i >= rtf.Length)
                break;

            current = rtf[i];

            if (!char.IsAsciiLetter((char)current))
            {
                switch (current)
                {
                    case (byte)'\'' when i + 2 < rtf.Length
                                         && byte.TryParse(Encoding.ASCII.GetString(rtf, i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value):
                        i += 2;
                        AppendByte(value);
                        break;
                    case (byte)'*':
                        isStarred = true;
                        break;
                    case (byte)'~':
                        AppendText(isHtml ? "&nbsp;" : "\u00A0");
                        break;
                    case (byte)'_':
                        AppendText(isHtml ? "&shy;" : "\u00AD");
                        break;
                    case (byte)'\\' or (byte)'{' or (byte)'}':
                        AppendByte(current);
                        break;
                }

                continue;
            }

            var wordStart = i;
            while (i < rtf.Length && char.IsAsciiLetter((char)rtf[i]))
                i++;

            var word = Encoding.ASCII.GetString(rtf, wordStart, i - wordStart);

            var numberStart = i;
            if (i < rtf.Length && rtf[i] == (byte)'-')
                i++;
            while (i < rtf.Length && char.IsAsciiDigit((char)rtf[i]))
                i++;

            int? parameter = int.TryParse(Encoding.ASCII.GetString(rtf, numberStart, i - numberStart), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                ? number
                : null;

            // One space after a control word belongs to it.
            if (i >= rtf.Length || rtf[i] != (byte)' ')
                i--;

            var wasStarred = isStarred;
            isStarred = false;

            switch (word)
            {
                case "ansicpg":
                    encoding = PstText.GetEncoding(parameter) ?? encoding;
                    break;
                case "fonttbl":
                    fontTableDepth = groups.Count;
                    break;
                case "f" when parameter is { } font:
                    if (fontTableDepth >= 0)
                    {
                        currentFont = font;
                    }
                    else
                    {
                        Flush();
                        group.FontEncoding = fonts.GetValueOrDefault(font);
                    }

                    break;
                case "fcharset" when fontTableDepth >= 0:
                    fonts[currentFont] = PstText.GetEncoding(GetCodePage(parameter ?? 0));
                    break;
                case "htmlrtf":
                    Flush();
                    group.IsRtfOnly = isHtml && parameter != 0;
                    break;
                case "htmltag":
                    Flush();
                    group.IsHtmlTag = true;
                    group.IsIgnored = false;
                    group.IsRtfOnly = false;
                    break;
                case "uc":
                    group.UnicodeSkip = Math.Max(0, parameter ?? 1);
                    break;
                case "u" when parameter is { } code:
                    AppendText(((char)(ushort)code).ToString());
                    skip = group.UnicodeSkip;
                    break;
                case "par" or "line":
                    AppendText("\r\n");
                    break;
                case "tab":
                    AppendText("\t");
                    break;
                case "lquote":
                    AppendText(isHtml ? "&lsquo;" : "\u2018");
                    break;
                case "rquote":
                    AppendText(isHtml ? "&rsquo;" : "\u2019");
                    break;
                case "ldblquote":
                    AppendText(isHtml ? "&ldquo;" : "\u201C");
                    break;
                case "rdblquote":
                    AppendText(isHtml ? "&rdquo;" : "\u201D");
                    break;
                case "bullet":
                    AppendText(isHtml ? "&bull;" : "\u2022");
                    break;
                case "endash":
                    AppendText(isHtml ? "&ndash;" : "\u2013");
                    break;
                case "emdash":
                    AppendText(isHtml ? "&mdash;" : "\u2014");
                    break;
                case "bin" when parameter is > 0:
                    i += parameter.Value;
                    break;
                case "colortbl" or "stylesheet" or "info" or "pict" or "object" or "header" or "footer":
                    group.IsIgnored = true;
                    break;
                default:
                    if (wasStarred)
                        group.IsIgnored = true;
                    break;
            }
        }

        Flush();

        var content = result.ToString().Trim('\0');
        if (string.IsNullOrWhiteSpace(content))
            return default;

        return isHtml ? (content, null) : (null, content.Trim());
    }

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> value) => data.AsSpan(0, Math.Min(data.Length, 4096)).IndexOf(value);

    /// <summary>The Windows code page of an RTF font character set.</summary>
    private static int? GetCodePage(int characterSet) => characterSet switch
    {
        128 => 932,
        129 => 949,
        134 => 936,
        136 => 950,
        161 => 1253,
        162 => 1254,
        163 => 1258,
        177 => 1255,
        178 => 1256,
        186 => 1257,
        204 => 1251,
        222 => 874,
        238 => 1250,
        _ => null
    };
}
