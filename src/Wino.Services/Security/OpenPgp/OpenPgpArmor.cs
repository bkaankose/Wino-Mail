#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace Wino.Services.Security.OpenPgp;

internal sealed record OpenPgpArmorBlock(string Type, byte[] Data, string? Charset);

/// <summary>
/// Reads the armored blocks of a text. The checksum line is optional since RFC 9580 and is ignored: the content of
/// every block has its own check.
/// </summary>
internal static class OpenPgpArmor
{
    private const string Begin = "-----BEGIN PGP ";
    private const string End = "-----END PGP ";
    private const string Tail = "-----";

    public const string Message = "MESSAGE";

    public static bool HasMessage(string? text)
        => text is not null && text.Contains(Begin + Message + Tail, StringComparison.Ordinal);

    public static List<OpenPgpArmorBlock> Read(string text)
    {
        var blocks = new List<OpenPgpArmorBlock>();
        string? type = null;
        string? charset = null;
        var isHeader = false;
        var body = new StringBuilder();

        foreach (var rawLine in text.AsSpan().EnumerateLines())
        {
            var line = rawLine.Trim();

            if (line.StartsWith(Begin) && line.EndsWith(Tail))
            {
                type = line[Begin.Length..^Tail.Length].ToString();
                charset = null;
                isHeader = true;
                body.Clear();
            }
            else if (type is null)
            {
                continue;
            }
            else if (line.StartsWith(End))
            {
                try
                {
                    blocks.Add(new OpenPgpArmorBlock(type, Convert.FromBase64String(body.ToString()), charset));
                }
                catch (FormatException)
                {
                }

                type = null;
            }
            else if (isHeader && line.Contains(": ", StringComparison.Ordinal))
            {
                if (line.StartsWith("Charset:", StringComparison.OrdinalIgnoreCase))
                    charset = line["Charset:".Length..].Trim().ToString();
            }
            else if (line.IsEmpty)
            {
                isHeader = false;
            }
            else if (line[0] != '=')
            {
                isHeader = false;
                body.Append(line);
            }
        }

        return blocks;
    }

    /// <summary>The binary data of an armored block, or the data itself when it is not armored.</summary>
    public static byte[] Decode(byte[] data)
        => Read(Encoding.Latin1.GetString(data)) is [var block, ..] ? block.Data : data;
}
