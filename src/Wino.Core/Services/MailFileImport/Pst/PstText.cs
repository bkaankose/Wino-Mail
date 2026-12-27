#nullable enable
using System;
using System.Text;

namespace Wino.Core.Services.MailFileImport.Pst;

internal static class PstText
{
    private const int UsAscii = 20127;

    // Windows-1252 needs the code page provider, which the shared service registration adds.
    public static Encoding DefaultEncoding => GetEncoding(1252) ?? Encoding.Latin1;

    public static Encoding? GetEncoding(int? codePage)
    {
        // 1200 and 1201 are UTF-16: they describe a Unicode item, never the bytes of an 8-bit text.
        if (codePage is null or <= 0 or 1200 or 1201)
            return null;

        try
        {
            return Encoding.GetEncoding(codePage == UsAscii ? 1252 : codePage.Value);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
